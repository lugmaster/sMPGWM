using Godot;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.ProjectileSystem;

[Category("Godot")]
public sealed class ProjectileBlastTests
{
    [Test]
    public void BlastHitsOverlappingHullsOnceAndRespectsLaunchFaction()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        world.ApproveSpawn(2, PlayerStartupData.Create());
        var shooter = world.Players[1].ControlledShip!;
        var direct = world.Players[2].ControlledShip!;
        shooter.GlobalPosition = direct.GlobalPosition = Vector2.Zero;
        shooter.ShipRuntime.SetFaction(3);
        direct.ShipRuntime.SetFaction(2);
        var shield = direct.ShipRuntime.Shield.Current;
        var shooterShield = shooter.ShipRuntime.Shield.Current;
        ShipRuntime Fighter(float x, int faction)
        {
            var ship = world.SpawnEntity(new(Guid.NewGuid().ToString("N"), "fighter", new(x, 0), Mathf.Pi, Vector2.Zero));
            ship.ShipRuntime.SetFaction(faction);
            return ship.ShipRuntime;
        }
        var ally = Fighter(10, 1);
        var overlapping = Fighter(125, 2);
        var outside = Fighter(128, 2);
        var damage = new DamageRequest(20, .8, 1, 15);
        Assert.That(ProjectileBlast.Apply(world, Vector2.Zero, 100, shooter.EntityId, 1, direct, 0, damage, 0), Is.True);
        Assert.That(direct.ShipRuntime.Shield.Current, Is.EqualTo(shield - 16));
        Assert.That(shooter.ShipRuntime.Shield.Current, Is.EqualTo(shooterShield));
        Assert.That(ally.Health.Current, Is.EqualTo(ally.Health.Capacity));
        Assert.That(overlapping.Health.Current, Is.EqualTo(overlapping.Health.Capacity - 20));
        Assert.That(outside.Health.Current, Is.EqualTo(outside.Health.Capacity));
    }

    [Test]
    public void WorldImpactInsideAHullDamagesItWithoutReportingDirectShieldContact()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, new PlayerStartupData("fighter"));
        var ship = world.Players[1].ControlledShip!;
        var shield = ship.ShipRuntime.Shield.Current;
        var contact = ProjectileBlast.Apply(world, ship.GlobalPosition, 1, "other", 2, null, 0, DamageRequest.Neutral(10), 0);
        Assert.That(contact, Is.False);
        Assert.That(ship.ShipRuntime.Shield.Current, Is.EqualTo(shield - 10));
    }
}
