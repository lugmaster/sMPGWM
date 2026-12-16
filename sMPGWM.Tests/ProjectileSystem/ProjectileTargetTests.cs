using Godot;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.ProjectileSystem;

[Category("Godot")]
public sealed class ProjectileTargetTests
{
    [Test]
    public void OnlyLivingHostilesWithinSensorRangeCanBeSelected()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var shooter = world.Players[1].ControlledShip!;
        shooter.GlobalPosition = Vector2.Zero;
        var target = world.SpawnEntity(new(Guid.NewGuid().ToString("N"), "fighter", new(1500, 0), 0, Vector2.Zero));
        string? Resolve(int index) => index switch { 1 => shooter.EntityId, 2 => target.EntityId, _ => null };
        ProjectileTarget Select(long selection) => ProjectileTarget.Select(world, shooter, selection, Resolve);
        target.ShipRuntime.SetFaction(2);
        Assert.That(Select(0), Is.EqualTo(default(ProjectileTarget)));
        Assert.That(Select(1), Is.EqualTo(default(ProjectileTarget)));
        Assert.That(Select(3), Is.EqualTo(default(ProjectileTarget)));
        Assert.That(Select(-2), Is.EqualTo(default(ProjectileTarget)));
        var locked = Select(2);
        Assert.That(locked.ShipId, Is.EqualTo(target.EntityId));
        target.GlobalPosition += Vector2.Right;
        Assert.That(Select(2), Is.EqualTo(default(ProjectileTarget)));
        Assert.That(locked.TryGetPosition(world, 1, out var current), Is.True);
        Assert.That(current, Is.EqualTo(target.GlobalPosition));
        target.GlobalPosition = Vector2.Right * 10;
        target.ShipRuntime.SetFaction(1);
        Assert.That(Select(2), Is.EqualTo(default(ProjectileTarget)));
        Assert.That(locked.TryGetPosition(world, 1, out _), Is.False);
        target.ShipRuntime.SetFaction(2);
        target.Teleport(target.GlobalPosition, 0, Vector2.Zero);
        Assert.That(locked.TryGetPosition(world, 1, out _), Is.False);
        var next = Select(2);
        Assert.That(next.TryGetPosition(world, 1, out _), Is.True);
        target.ShipRuntime.SetHealthCurrent(0);
        Assert.That(Select(2), Is.EqualTo(default(ProjectileTarget)));
        Assert.That(next.TryGetPosition(world, 1, out _), Is.False);
    }
}
