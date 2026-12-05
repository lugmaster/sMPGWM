using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class AsteroidAdmissionOwnershipTests
{
    [Test]
    public async Task ObsoleteInstallerCannotCleanUpSameIdReplacementAfterNativePreparationYield()
    {
        var assets = AsteroidRuntimeTestData.Assets();
        var family = assets.Definitions.Fields[0].Families[0].FamilyIndex;
        var appearance = assets.Definitions.Families[family].AppearanceIndices[0];
        AsteroidInstanceRecord[] records =
        [
            new(17, 1, appearance, new Vector2(-600, 0), 0),
            new(43, 1, appearance, Vector2.Zero, 0),
            new(91, 1, appearance, new Vector2(600, 0), 0)
        ];
        AsteroidFieldRecord[] fields = [new(1, 0, Vector2.Zero, records.Length) { Radius = 8000 }];
        var original = new AsteroidFieldLayout(1, 92, fields, records);
        var replacement = new AsteroidFieldLayout(1, 92, fields, [records[2], records[0], records[1]]);
        var originalMining = new AsteroidMiningSnapshot[records.Length];
        var replacementMining = new AsteroidMiningSnapshot[records.Length];
        for (var slot = 0; slot < records.Length; slot++)
        {
            originalMining[slot] = new AsteroidMiningState(records[slot].InstanceId, 100, 0).Snapshot;
            replacementMining[slot] = originalMining[slot] with { Generation = 2 };
        }
        var rowsProperty = typeof(GameConfig).GetProperty(nameof(GameConfig.AsteroidAdmissionRowsPerFrame))!;
        var oldRows = GameConfig.AsteroidAdmissionRowsPerFrame;
        var world = new GameWorld();
        try
        {
            rowsProperty.SetValue(null, 1);
            await world.PrepareAsteroidCapacityAsync(assets, records.Length, () => Task.CompletedTask, CancellationToken.None);
            var pool = world.GetNode<Node2D>("AsteroidPool");
            var bodies = new AsteroidBody[pool.GetChildCount()];
            for (var slot = 0; slot < bodies.Length; slot++) bodies[slot] = pool.GetChild<AsteroidBody>(slot);
            var replaced = false;
            AsteroidFieldRuntime? installedReplacement = null;
            Assert.ThrowsAsync<OperationCanceledException>(async () => await world.InstallAsteroidFieldAsync(assets,
                original, originalMining, ReplaceAtNativeYield, CancellationToken.None));
            Assert.That(replaced, Is.True);
            Assert.That(world.AsteroidFields[1], Is.SameAs(installedReplacement));
            for (var frame = 0; frame < records.Length + 2; frame++) world._Process(0);
            Assert.That(world.IsAsteroidFieldReady(1), Is.True);
            Assert.That(world.AsteroidInstanceCount, Is.EqualTo(records.Length));
            Assert.That(pool.GetChildCount(), Is.EqualTo(bodies.Length));
            for (var slot = 0; slot < bodies.Length; slot++)
            {
                Assert.That(pool.GetChild<AsteroidBody>(slot), Is.SameAs(bodies[slot]));
                Assert.That(bodies[slot].Generation, Is.EqualTo(2));
                Assert.That(bodies[slot].CollisionLayer, Is.Not.Zero);
                Assert.That(bodies[slot].Visible, Is.True);
            }
            for (var slot = 0; slot < replacement.Instances.Count; slot++)
            {
                var id = replacement.Instances[slot].InstanceId;
                Assert.That(world.TryGetAsteroidIdentity(id, out var field, out var generation, out var actualSlot), Is.True);
                Assert.That((field, generation, actualSlot), Is.EqualTo((1, 2L, slot)));
                Assert.That(world.GetAsteroidMiningState(id).Snapshot.Generation, Is.EqualTo(2));
            }

            async Task ReplaceAtNativeYield()
            {
                if (replaced) return;
                var bound = 0;
                foreach (var body in bodies) if (body.AsteroidInstanceId != 0) bound++;
                if (bound == 0) return;
                Assert.That(bound, Is.LessThan(records.Length));
                var obsolete = world.AsteroidFields[1];
                Assert.That(obsolete.NativeState, Is.EqualTo(AsteroidNativeState.Preparing));
                replaced = true;
                world.RemoveAsteroidField(1);
                Assert.That(obsolete.NativeState, Is.EqualTo(AsteroidNativeState.Retiring));
                Assert.That(world.AsteroidInstanceCount, Is.Zero);
                await world.InstallAsteroidFieldAsync(assets, replacement, replacementMining,
                    () => Task.CompletedTask, CancellationToken.None);
                Assert.That(obsolete.NativeState, Is.EqualTo(AsteroidNativeState.Dormant));
                installedReplacement = world.AsteroidFields[1];
                Assert.That(installedReplacement, Is.Not.SameAs(obsolete));
                Assert.That(world.MarkAsteroidFieldSynchronized(1, 2), Is.True);
            }
        }
        finally
        {
            world.Clear();
            world.Free();
            rowsProperty.SetValue(null, oldRows);
        }
    }
}
