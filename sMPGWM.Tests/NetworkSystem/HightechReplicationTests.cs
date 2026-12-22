using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class HightechReplicationTests
{
    [Test]
    public void FullAndIncrementalUpdatesPreserveCloakBlockAndToolState()
    {
        using var host = ShipRuntimeFixture.WithCombatSystems();
        using var publisher = new GameplayDeltaState();
        using var receiver = new GameplayDeltaReceiver();
        var world = new GameWorld();
        try
        {
            world.ApproveSpawn(1, PlayerStartupData.Create());
            var replica = world.Players[1].ControlledShip!;
            var definitions = GameplayDefinitions.Current;
            string? Resolve(int index) => index == 1 ? replica.EntityId : null;
            void Publish()
            {
                var captured = new ShipGameplaySyncState();
                host.CaptureSyncState(captured);
                using var rows = new Godot.Collections.Array { publisher.Encode(1, captured)! };
                Assert.That(receiver.Apply(rows, world, definitions, Resolve), Is.True);
                Assert.That(replica.ShipRuntime.Hightech, Is.EqualTo(host.Hightech));
                using var row = GameplaySnapshotCodec.Encode(replica.EntityId, captured);
                using var baseline = new Godot.Collections.Array { row };
                Assert.That(GameplaySnapshotCodec.TryDecode(baseline, definitions, out var entries), Is.True);
                Assert.That(entries[0].Hightech, Is.EqualTo(host.Hightech));
                row[19].AsGodotArray()[4] = 4;
                Assert.That(GameplaySnapshotCodec.TryDecode(baseline, definitions, out _), Is.False);
            }

            for (var i = 0; i < 100; i++) host.AdvanceResources(i);
            using var abilities = new AbilityRuntime(definitions);
            Assert.That(abilities.Cast("shieldBlock", new(host, host, 0), 100), Is.EqualTo(AbilityActivationResult.Accepted));
            Publish();
            host.StartCloak("cloak", 101, 40, 360, 1, null);
            Publish();
            host.AdvanceResources(118);
            Publish();
            host.Decloak(119);
            host.SetTools(true, true, 4);
            Publish();
        }
        finally { world.Clear(); world.Free(); }
    }
}
