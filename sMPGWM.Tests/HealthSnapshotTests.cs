using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class HealthSnapshotTests
{
    [Test]
    public void HealthRoundTripPreservesCapacityCurrentAndRevisionOrdering()
    {
        var definitions = GameplayTestData.Load();
        using var host = new ShipRuntime(150);
        using var client = new ShipRuntime();
        host.InitializeResources();
        host.SetHealthCurrent(87);
        var entity = Guid.NewGuid().ToString("N");
        Assert.That(GameplaySnapshotCodec.TryDecode(new() { GameplaySnapshotCodec.Encode(entity, host.CaptureForSync()) }, definitions, out var entries), Is.True);
        var entry = entries[0];
        Assert.That(entry.Stats.HealthCapacity, Is.EqualTo(150));
        Assert.That(entry.HealthCurrent, Is.EqualTo(87));
        Assert.That(client.Confirm(entry.Revision, entry.Current, entry.Behaviours, entry.FactionId, entry.Conditions,
            entry.Stats, entry.EnergyCurrent, entry.EnergyDepleted, entry.ShieldProtectionAvailable, entry.ShieldDowntimeDeadline,
            entry.AuthoritativeTick, entry.ConfigurationRevision, entry.AfterburnerActive, entry.HealthCurrent, entry.InstalledShipConfiguration), Is.True);
        Assert.That(client.Health, Is.EqualTo(host.Health));
        host.SetHealthCurrent(0);
        Assert.That(GameplaySnapshotCodec.TryDecode(new() { GameplaySnapshotCodec.Encode(entity, host.CaptureForSync()) }, definitions, out entries), Is.True);
        var depleted = entries[0];
        Assert.That(client.Confirm(depleted.Revision, depleted.Current, depleted.Behaviours, depleted.FactionId, depleted.Conditions,
            depleted.Stats, depleted.EnergyCurrent, depleted.EnergyDepleted, depleted.ShieldProtectionAvailable, depleted.ShieldDowntimeDeadline,
            depleted.AuthoritativeTick, depleted.ConfigurationRevision, depleted.AfterburnerActive, depleted.HealthCurrent, depleted.InstalledShipConfiguration), Is.True);
        Assert.That(client.Health.Current, Is.Zero);
        Assert.That(client.Health.Capacity, Is.EqualTo(150));
        Assert.That(client.Confirm(entry.Revision, entry.Current, entry.Behaviours, entry.FactionId, entry.Conditions,
            entry.Stats, entry.EnergyCurrent, entry.EnergyDepleted, entry.ShieldProtectionAvailable, entry.ShieldDowntimeDeadline,
            entry.AuthoritativeTick, entry.ConfigurationRevision, entry.AfterburnerActive, entry.HealthCurrent, entry.InstalledShipConfiguration), Is.False);
        Assert.That(client.Health.Current, Is.Zero);
    }

    [Test]
    public void MalformedHealthSnapshotsAreRejectedAtomically()
    {
        var definitions = GameplayTestData.Load();
        using var host = new ShipRuntime(150);
        host.InitializeResources();
        foreach (var mode in new[] { "capacityType", "currentType", "negativeCapacity", "negativeCurrent", "capacityNaN", "currentNaN", "infiniteCapacity", "infiniteCurrent", "overCapacity", "missing" })
        {
            var row = GameplaySnapshotCodec.Encode(Guid.NewGuid().ToString("N"), host.CaptureForSync());
            var values = row[6].AsFloat64Array();
            if (mode == "capacityType") row[6] = new Godot.Collections.Array { 150 };
            else if (mode == "currentType") row[16] = "150";
            else if (mode == "negativeCapacity") values[14] = -1d;
            else if (mode == "negativeCurrent") row[16] = -1d;
            else if (mode == "capacityNaN") values[14] = double.NaN;
            else if (mode == "currentNaN") row[16] = double.NaN;
            else if (mode == "infiniteCapacity") values[14] = double.PositiveInfinity;
            else if (mode == "infiniteCurrent") row[16] = double.PositiveInfinity;
            else if (mode == "overCapacity") row[16] = 151d;
            else row.RemoveAt(16);
            if (mode != "capacityType") row[6] = values;
            var rows = new Godot.Collections.Array { GameplaySnapshotCodec.Encode(Guid.NewGuid().ToString("N"), host.CaptureForSync()), row };
            Assert.That(GameplaySnapshotCodec.TryDecode(rows, definitions, out var rejected), Is.False, mode);
            Assert.That(rejected, Is.Empty, mode);
        }
    }
}


