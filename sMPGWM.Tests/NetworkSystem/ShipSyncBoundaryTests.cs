using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class ShipSyncBoundaryTests
{
    [Test]
    public void CapturesAreIndependentAndConfirmationDoesNotRepeatGameplay()
    {
        GameplayTestData.Load();
        var world = new GameWorld();
        try
        {
            world.ApproveSpawn(1, PlayerStartupData.Create());
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var host = world.Players[1].ControlledShip!;
            var replica = world.Players[2].ControlledShip!;
            host.ShipRuntime.SetHealthCurrent(75);
            var first = new ShipGameplaySyncState();
            var second = new ShipGameplaySyncState();
            host.CaptureGameplaySyncState(first);
            host.CaptureGameplaySyncState(second);
            Assert.That(first.Revision, Is.EqualTo(second.Revision));
            host.ShipRuntime.SetHealthCurrent(50);
            Assert.That(first.HealthCurrent, Is.EqualTo(75));
            Assert.That(replica.ValidateGameplaySyncState(first), Is.True);
            Assert.That(replica.ApplyGameplaySyncState(first), Is.True);
            var revision = replica.ShipRuntime.Revision;
            Assert.That(replica.ApplyGameplaySyncState(first), Is.False);
            Assert.That(replica.ShipRuntime.Revision, Is.EqualTo(revision));
            Assert.That(replica.ShipRuntime.Health.Current, Is.EqualTo(75));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void WeaponSectionsReportTheirEquipmentDependencyWithoutChangingGameplay()
    {
        GameplayTestData.Load();
        var world = new GameWorld();
        try
        {
            world.ApproveSpawn(1, PlayerStartupData.Create());
            var ship = world.Players[1].ControlledShip!;
            var revision = ship.ShipRuntime.Revision;
            Assert.That(ship.ApplyWeaponSyncState([], ship.EquipmentSyncRevision + 1, 0),
                Is.EqualTo(ShipSyncApplyResult.MissingBaseline));
            Assert.That(ship.ShipRuntime.Revision, Is.EqualTo(revision));
            Assert.That(ship.ApplyWeaponSyncState([], ship.EquipmentSyncRevision - 1, 0),
                Is.EqualTo(ShipSyncApplyResult.Stale));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void MissingGameplayBaselineDoesNotBlockAnIndependentShipUpdate()
    {
        var definitions = GameplayTestData.Load();
        var world = new GameWorld();
        using var firstHost = new ShipRuntime(100);
        using var secondHost = new ShipRuntime(100);
        using var firstPublisher = new GameplayDeltaState();
        using var secondPublisher = new GameplayDeltaState();
        using var receiver = new GameplayDeltaReceiver();
        firstHost.InitializeResources(); secondHost.InitializeResources();
        firstHost.SetFaction(7); secondHost.SetFaction(7);
        try
        {
            world.ApproveSpawn(1, PlayerStartupData.Create());
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var first = world.Players[1].ControlledShip!;
            var second = world.Players[2].ControlledShip!;
            string? Resolve(int index) => index == 1 ? first.EntityId : index == 2 ? second.EntityId : null;
            Assert.That(receiver.Apply(new() { firstPublisher.Encode(1, firstHost.CaptureForSync())!,
                secondPublisher.Encode(2, secondHost.CaptureForSync())! }, world, definitions, Resolve), Is.True);
            firstHost.SetHealthCurrent(80); secondHost.SetHealthCurrent(70);
            using var missing = firstPublisher.Encode(1, firstHost.CaptureForSync())!.Duplicate(true);
            missing[1] = firstHost.Revision;
            Assert.That(receiver.Apply(new() { missing, secondPublisher.Encode(2, secondHost.CaptureForSync())! },
                world, definitions, Resolve), Is.False);
            Assert.That(receiver.LastApplyResult, Is.EqualTo(ShipSyncApplyResult.MissingBaseline));
            Assert.That(first.ShipRuntime.Health.Current, Is.EqualTo(100));
            Assert.That(second.ShipRuntime.Health.Current, Is.EqualTo(70));
        }
        finally { world.Clear(); world.Free(); }
    }
}
