using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.MovementSystem;

[Category("Godot")]
public sealed class ShieldBlockMovementTests
{
    [Test]
    public void BlockingPreservesMomentumAndHalvesChangesToVelocity()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        context.GameWorld.ApproveSpawn(1, new("fighter_m"));
        var ship = context.GameWorld.Players[1].ControlledShip!;
        var stats = ship.MovementConfiguration;
        var forward = new ShipInputState { Direction = Vector2.Right };
        var boost = forward with { Afterburner = true };
        var cruise = Vector2.Right * stats.Speed;
        var reverse = forward with { Direction = Vector2.Left };
        var brake = forward with { Brake = true };
        var start = Step(Vector2.Zero, forward);
        var boostedStart = Step(Vector2.Zero, boost);
        var reversing = Step(cruise, reverse);
        var braking = Step(cruise, brake);
        ship.Velocity = cruise;
        var stoppingDistance = ship.ComputeBrakingDistance();

        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        ship.AbilitySelection.Replace([new("shieldBlock", AbilitySourceKind.Equipment, "shield_generator")]);
        Assert.That(ship.AbilitySelection.TryGetSource("shieldBlock", out var source), Is.True);
        Assert.That(ship.RequestAbility(abilities, "shieldBlock", source, ship, 1), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.Velocity, Is.EqualTo(cruise));
        Assert.That(ship.ComputeBrakingDistance(), Is.EqualTo(2 * stoppingDistance).Within(.001f));
        Assert.That(Step(cruise, default), Is.EqualTo(cruise.X));
        Assert.That(Step(cruise, forward), Is.EqualTo(cruise.X));
        Assert.That(Step(Vector2.Right * stats.AfterBurnerSpeed, boost), Is.EqualTo(stats.AfterBurnerSpeed));
        Assert.That(Step(Vector2.Zero, forward), Is.EqualTo(start / 2).Within(.0001f));
        Assert.That(Step(Vector2.Zero, boost), Is.EqualTo(boostedStart / 2).Within(.0001f));
        Assert.That(Step(cruise, reverse), Is.EqualTo((cruise.X + reversing) / 2).Within(.0001f));
        Assert.That(Step(cruise, brake), Is.EqualTo((cruise.X + braking) / 2).Within(.0001f));
        Assert.That(Step(cruise, new() { AutomaticBraking = true }), Is.EqualTo((cruise.X + braking) / 2).Within(.0001f));

        ship.ShipRuntime.StopShieldBlock();
        Assert.That(Step(Vector2.Zero, forward), Is.EqualTo(start));
        Assert.That(Step(cruise, brake), Is.EqualTo(braking));

        float Step(Vector2 velocity, ShipInputState input)
        {
            ship.Restore(new Vector2(10000, 10000), 0, velocity, input);
            ship.Simulate(1d / 60);
            return ship.Velocity.X;
        }
    }

    [Test]
    public void TurnSpeedScalesIndependentlyAndRecoversWhenTheShieldBreaks()
    {
        using var context = new TestWorldContext(new StartLoadout());
        context.GameWorld.ApproveSpawn(1, new("fighter_m"));
        var ship = context.GameWorld.Players[1].ControlledShip!;
        var data = GameplayDefinitions.Current;
        var block = (ShieldBlockEffect)data.Effects.GetById("shieldBlock");
        Assert.That(block.RotationFactor, Is.EqualTo(.5f));
        var ability = data.AbilityDefinitions.GetById("shieldBlock");
        var normal = Turn();
        Assert.That(normal, Is.Positive);
        ship.ShipRuntime.StartShieldBlock(1, block, ability, null);
        Assert.That(Turn(), Is.EqualTo(normal / 2).Within(.000001f));
        ship.ShipRuntime.StopShieldBlock();
        ship.ShipRuntime.StartShieldBlock(2, block with { RotationFactor = .75f }, ability, null);
        Assert.That(Turn(), Is.EqualTo(normal * .75f).Within(.000001f));
        ship.ShipRuntime.SetShieldCurrent(0);
        Assert.That(Turn(), Is.EqualTo(normal));

        float Turn()
        {
            ship.Restore(new Vector2(10000, 10000), 0, Vector2.Zero, new() { HasAim = true, AimAngle = 2 });
            ship.Simulate(1d / 60);
            return ship.GlobalRotation;
        }
    }
}
