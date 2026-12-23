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
        var boundary = Vector2.Right * (float)shooter.SensorCapabilities.Range;
        var target = world.SpawnEntity(new(Guid.NewGuid().ToString("N"), "fighter", boundary, 0, Vector2.Zero));
        string? Resolve(int index) => index switch { 1 => shooter.EntityId, 2 => target.EntityId, _ => null };
        ProjectileTarget Select(long selection) => ProjectileTarget.Select(world, shooter, selection, Resolve, TargetCategories.Enemy);
        target.ShipRuntime.SetFaction(2);
        Assert.That(Select(0), Is.EqualTo(default(ProjectileTarget)));
        Assert.That(Select(1), Is.EqualTo(default(ProjectileTarget)));
        Assert.That(Select(3), Is.EqualTo(default(ProjectileTarget)));
        Assert.That(Select(-2), Is.EqualTo(default(ProjectileTarget)));
        var locked = Select(2);
        Assert.That(locked.ShipId, Is.EqualTo(target.EntityId));
        target.GlobalPosition += Vector2.Right;
        Assert.That(Select(2), Is.EqualTo(default(ProjectileTarget)));
        Assert.That(locked.TryGetPosition(world, shooter.EntityId, 1, TargetCategories.Enemy, out var current), Is.True);
        Assert.That(current, Is.EqualTo(target.GlobalPosition));
        target.GlobalPosition = Vector2.Right * 10;
        target.ShipRuntime.SetFaction(0);
        Assert.That(Select(2), Is.EqualTo(default(ProjectileTarget)));
        Assert.That(locked.TryGetPosition(world, shooter.EntityId, 1, TargetCategories.Enemy, out _), Is.False);
        const TargetCategories support = TargetCategories.Neutral | TargetCategories.Allied;
        var supportLock = ProjectileTarget.Select(world, shooter, 2, Resolve, support);
        Assert.That(supportLock.ShipId, Is.EqualTo(target.EntityId));
        target.ShipRuntime.SetFaction(1);
        Assert.That(Select(2), Is.EqualTo(default(ProjectileTarget)));
        Assert.That(locked.TryGetPosition(world, shooter.EntityId, 1, TargetCategories.Enemy, out _), Is.False);
        Assert.That(supportLock.TryGetPosition(world, shooter.EntityId, 1, support, out _), Is.True);
        target.ShipRuntime.SetFaction(2);
        Assert.That(supportLock.TryGetPosition(world, shooter.EntityId, 1, support, out _), Is.False);
        target.Teleport(target.GlobalPosition, 0, Vector2.Zero);
        Assert.That(locked.TryGetPosition(world, shooter.EntityId, 1, TargetCategories.Enemy, out _), Is.False);
        var next = Select(2);
        Assert.That(next.TryGetPosition(world, shooter.EntityId, 1, TargetCategories.Enemy, out _), Is.True);
        target.ShipRuntime.SetHealthCurrent(0);
        Assert.That(Select(2), Is.EqualTo(default(ProjectileTarget)));
        Assert.That(next.TryGetPosition(world, shooter.EntityId, 1, TargetCategories.Enemy, out _), Is.False);
    }
}
