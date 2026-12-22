using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class WeaponSettingsReplicationTests
{
    [Test]
    public void JoiningPlayerReceivesWeaponPowerThenIndependentPermissionAndPowerChanges()
    {
        var host = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        var client = new GameWorld();
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        root.AddChild(host);
        root.AddChild(client);
        using var publisher = new GameplayDeltaState();
        using var receiver = new GameplayDeltaReceiver();
        try
        {
            host.ApproveSpawn(1, PlayerStartupData.Create());
            client.ApplyTopology(host.CaptureTopology());
            var source = host.Players[1].ControlledShip!.ShipRuntime;
            var replica = client.Players[1].ControlledShip!;
            var runtime = replica.ShipRuntime;
            source.SetAttackPermissions(TargetCategories.Neutral | TargetCategories.Allied);
            Assert.That(source.TryToggleWeaponSystems(1), Is.True);
            var state = source.CaptureForSync();
            using var row = GameplaySnapshotCodec.Encode(replica.EntityId, state);
            using var rows = new Godot.Collections.Array { row };
            Assert.That(GameplaySnapshotCodec.TryDecode(rows, GameplayDefinitions.Current, out var decoded), Is.True);
            Assert.That(replica.ApplyGameplaySyncState(decoded[0]), Is.True);
            Assert.That(runtime.AttackPermissions, Is.EqualTo(source.AttackPermissions));
            Assert.That(runtime.WeaponSystemsEnabled, Is.False);
            Assert.That(runtime.WeaponReactivationTick, Is.EqualTo(source.WeaponReactivationTick));
            receiver.Seed(replica.EntityId, replica);
            publisher.Encode(1, state);

            source.SetAttackPermissions(TargetCategories.Neutral);
            var delta = publisher.Encode(1, source.CaptureForSync())!;
            Assert.That(delta[3].AsGodotArray(), Is.Empty);
            using var updates = new Godot.Collections.Array { delta };
            string? Resolve(int index) => index == 1 ? replica.EntityId : null;
            Assert.That(receiver.Apply(updates, client, GameplayDefinitions.Current, Resolve), Is.True);
            Assert.That(runtime.AttackPermissions, Is.EqualTo(TargetCategories.Neutral));
            Assert.That(runtime.WeaponSystemsEnabled, Is.False);

            Assert.That(source.TryToggleWeaponSystems(source.WeaponReactivationTick), Is.True);
            updates[0] = publisher.Encode(1, source.CaptureForSync())!;
            Assert.That(receiver.Apply(updates, client, GameplayDefinitions.Current, Resolve), Is.True);
            Assert.That(runtime.WeaponSystemsEnabled, Is.True);
            Assert.That(runtime.WeaponReactivationTick, Is.Zero);
            Assert.That(runtime.AttackPermissions, Is.EqualTo(TargetCategories.Neutral));
            Assert.That(runtime.EnergyConsumption, Is.EqualTo(source.EnergyConsumption));
        }
        finally
        {
            client.Clear();
            client.Free();
            host.Clear();
            host.Free();
        }
    }

    [TestCase(14, 8, -1L)]
    [TestCase(14, 8, long.MaxValue)]
    [TestCase(13, 7, (long)TargetCategories.Self)]
    [TestCase(13, 7, (long)TargetCategories.Enemy)]
    [TestCase(13, 7, 256L)]
    public void InvalidWeaponSettingsAreRejectedInSnapshotsAndDeltas(int snapshotIndex, int resourceIndex, long invalid)
    {
        using var runtime = ShipRuntimeFixture.WithCombatSystems();
        var state = runtime.CaptureForSync();
        using var row = GameplaySnapshotCodec.Encode(Guid.NewGuid().ToString("N"), state);
        using var rows = new Godot.Collections.Array { row };
        using var publisher = new GameplayDeltaState();
        using var resources = publisher.Encode(1, state)![5].AsGodotArray();
        Assert.That(GameplaySnapshotCodec.TryDecode(rows, GameplayDefinitions.Current, out _), Is.True);
        Assert.That(GameplayDeltaState.TryReadResources(resources, GameplayDefinitions.Current, out _), Is.True);
        row[snapshotIndex] = invalid;
        resources[resourceIndex] = invalid;
        Assert.That(GameplaySnapshotCodec.TryDecode(rows, GameplayDefinitions.Current, out _), Is.False);
        Assert.That(GameplayDeltaState.TryReadResources(resources, GameplayDefinitions.Current, out _), Is.False);
    }
}
