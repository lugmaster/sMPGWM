using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class ToolEnergyReplicationTests
{
    [Test]
    public void SnapshotAndResourceDeltaPreserveHeldDemand()
    {
        using var runtime = ShipRuntimeFixture.WithCombatSystems();
        runtime.SetTools(true, false, 2);
        var captured = new ShipGameplaySyncState();
        runtime.CaptureSyncState(captured);
        using var row = GameplaySnapshotCodec.Encode(Guid.NewGuid().ToString("N"), captured);
        using var rows = new Godot.Collections.Array { row };
        Assert.That(GameplaySnapshotCodec.TryDecode(rows, GameplayDefinitions.Current, out var entries), Is.True);
        Assert.That(entries[0].ToolEnergyConsumption, Is.EqualTo(2));
        Assert.That(entries[0].Hightech.MiningActive, Is.True);
        Assert.That(entries[0].Hightech.RepairActive, Is.False);
        using var delta = new GameplayDeltaState();
        var encoded = delta.Encode(1, captured)!;
        using var resources = encoded[5].AsGodotArray();
        Assert.That(GameplayDeltaState.TryReadResources(resources, GameplayDefinitions.Current, out var update), Is.True);
        Assert.That(update.ToolEnergyConsumption, Is.EqualTo(2));
        Assert.That(update.Hightech.MiningActive, Is.True);
        Assert.That(runtime.ValidResources(update), Is.True);
        row[18] = double.NaN;
        Assert.That(GameplaySnapshotCodec.TryDecode(rows, GameplayDefinitions.Current, out _), Is.False);
        row[18] = -1d;
        Assert.That(GameplaySnapshotCodec.TryDecode(rows, GameplayDefinitions.Current, out _), Is.False);
    }
}
