using Godot;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.MovementSystem;

public sealed class ShipLocalAvoidanceTests
{
    [Test, Category("Godot")]
    public void CrowdedAgentsSeparateWhileKeepingCombatAim()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        try
        {
            world.ApproveSpawn(1, new("fighter"));
            world.Players[1].ControlledShip!.GlobalPosition = new(200, 0);
            var first = world.AgentSpawner.Spawn("alien_fighter", new(0, -20), 0, 2);
            var second = world.AgentSpawner.Spawn("alien_fighter", new(0, 20), 0, 2);
            first.Agent!.Step(world, abilities, 1);
            second.Agent!.Step(world, abilities, 1);
            Assert.That(first.ShipInputState.Direction.Y, Is.LessThan(0));
            Assert.That(second.ShipInputState.Direction.Y, Is.GreaterThan(0));
            Assert.That(first.ShipInputState.Brake, Is.False);
            Assert.That(second.ShipInputState.Brake, Is.False);
            Assert.That(first.ShipInputState.AimAngle, Is.EqualTo(new Vector2(200, 20).Angle()));
            Assert.That(second.ShipInputState.AimAngle, Is.EqualTo(new Vector2(200, -20).Angle()));
            Assert.That(first.ShipInputState.Direction.Length(), Is.LessThanOrEqualTo(1));
        }
        finally { world.Free(); }
    }

    [Test]
    public void DistantAndDivergingShipsNeedNoSteering()
    {
        Assert.That(ShipLocalAvoidance.Repulsion(new(150, 0), Vector2.Zero, true), Is.EqualTo(Vector2.Zero));
        Assert.That(ShipLocalAvoidance.Repulsion(new(150, 0), new(500, 0), true), Is.EqualTo(Vector2.Zero));
    }

    [Test]
    public void NeighboursSeparateWithEqualAndOppositeSteering()
    {
        var left = ShipLocalAvoidance.Repulsion(new(40, 0), Vector2.Zero, true);
        var right = ShipLocalAvoidance.Repulsion(new(-40, 0), Vector2.Zero, false);
        Assert.That(left.X, Is.LessThan(0));
        Assert.That(right, Is.EqualTo(-left));
        Assert.That(left.Length(), Is.LessThanOrEqualTo(1));
    }

    [Test]
    public void HeadOnApproachSteersBeforeShipsTouch()
    {
        var left = ShipLocalAvoidance.Repulsion(new(120, 0), new(-400, 0), true);
        var right = ShipLocalAvoidance.Repulsion(new(-120, 0), new(400, 0), false);
        Assert.That(left.Y, Is.Not.Zero);
        Assert.That(right, Is.EqualTo(-left));
    }

    [Test]
    public void CoincidentShipsUseStableOppositeDirections()
    {
        var first = ShipLocalAvoidance.Repulsion(Vector2.Zero, Vector2.Zero, true);
        var second = ShipLocalAvoidance.Repulsion(Vector2.Zero, Vector2.Zero, false);
        Assert.That(first.IsFinite(), Is.True);
        Assert.That(first.Length(), Is.EqualTo(1));
        Assert.That(second, Is.EqualTo(-first));
    }
}
