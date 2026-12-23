using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class ResourceSnapshotTests
{
    [Test]
    public void DrainDowntimeAndMalformedStateRoundTrip()
    {
        var definitions = GameplayTestData.Load();
        var host = ShipRuntimeFixture.WithShield(0, 0);
        var stats = new ResolvedShipStats(200, 300, 4, 100, 200, 10, 20, 100, 10, 17.5, 1000, 5, 10, 100) { EnergyPerShieldPoint = 2 };
        host.ApplyTestStats(stats, 1);
        host.InitializeResources();
        Assert.That(host.TrySpendEnergy(host.Energy.Capacity), Is.True);
        host.AdvanceResources(1);
        Assert.That(host.Shield.Current, Is.GreaterThan(0));
        Assert.That(host.ShieldProtectionAvailable, Is.False);
        var entity = Guid.NewGuid().ToString("N");
        var rows = new Godot.Collections.Array { GameplaySnapshotCodec.Encode(entity, host.CaptureForSync()) };
        Assert.That(GameplaySnapshotCodec.TryDecode(rows, definitions, out var decoded), Is.True);
        var entry = decoded[0];
        var client = ShipRuntimeFixture.WithShield(0, 0);
        Assert.That(client.Confirm(entry.Revision, entry.Current, entry.Behaviours, entry.FactionId, entry.Conditions,
            entry.Stats, entry.EnergyCurrent, entry.EnergyDepleted, entry.ShieldProtectionAvailable, entry.ShieldDowntimeDeadline,
            entry.AuthoritativeTick, entry.ConfigurationRevision, entry.AfterburnerActive, 0, entry.InstalledShipConfiguration), Is.True);
        Assert.That(client.Shield, Is.EqualTo(host.Shield));
        Assert.That(client.Energy, Is.EqualTo(host.Energy));
        Assert.That(client.MovementAvailable, Is.False);
        for (var tick = 2; tick <= 62; tick++) host.AdvanceResources(tick);
        Assert.That(host.Shield.Current, Is.Zero);
        Assert.That(host.ShieldDowntimeDeadline, Is.GreaterThan(host.AuthoritativeTick));
        Assert.That(GameplaySnapshotCodec.TryDecode(new() { GameplaySnapshotCodec.Encode(entity, host.CaptureForSync()) }, definitions, out decoded), Is.True);
        Assert.That(decoded[0].ShieldDowntimeDeadline, Is.EqualTo(host.ShieldDowntimeDeadline));
        Assert.That(decoded[0].ShieldRecoveryRestored, Is.Zero);
        Assert.That(decoded[0].Stats.EnergyPerShieldPoint, Is.EqualTo(2));
        Assert.That(decoded[0].Stats.ShieldRecoveryPerSecond, Is.EqualTo(17.5));
        foreach (var mode in new[] { "energy", "protection", "presence", "numeric", "revision", "condition", "rate", "recoveryRate", "recovery", "cost" })
        {
            var row = GameplaySnapshotCodec.Encode(Guid.NewGuid().ToString("N"), host.CaptureForSync());
            if (mode == "energy") row[8] = 101d;
            else if (mode == "protection") row[12] = row[12].AsInt32() | 2;
            else if (mode == "presence") row[7] = 0;
            else if (mode == "revision") row[9] = -1L;
            else if (mode == "rate") { var rateValues = row[6].AsFloat64Array(); rateValues[8] = 0; row[6] = rateValues; }
            else if (mode == "recoveryRate") { var values = row[6].AsFloat64Array(); values[16] = 0; row[6] = values; }
            else if (mode == "cost") { var statsValues = row[6].AsFloat64Array(); statsValues[15] = -1; row[6] = statsValues; }
            else if (mode == "recovery") row[22] = 101d;
            else if (mode == "condition") row[5] = new Godot.Collections.Array();
            else
            {
                var values = row[6].AsFloat64Array();
                values[0] = double.PositiveInfinity;
                row[6] = values;
            }
            Assert.That(GameplaySnapshotCodec.TryDecode(new() { GameplaySnapshotCodec.Encode(entity, host.CaptureForSync()), row }, definitions, out var rejected), Is.False);
            Assert.That(rejected, Is.Empty);
        }
    }

    [Test]
    public void AfterburnerDemandAndStateRoundTripAndRejectMalformedValues()
    {
        var definitions = GameplayTestData.Load();
        var stats = new ResolvedShipStats(0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 8.5, 8, 0) { AfterBurnerEnergyConsumption = 9 };
        var host = new ShipRuntime();
        host.ApplyTestStats(stats, 0);
        host.SetAfterburner(true);
        host.AdvanceResources(1);
        var entity = Guid.NewGuid().ToString("N");
        Assert.That(GameplaySnapshotCodec.TryDecode(new() { GameplaySnapshotCodec.Encode(entity, host.CaptureForSync()) }, definitions, out var decoded), Is.True);
        var entry = decoded[0];
        Assert.That(entry.AfterburnerActive, Is.True);
        Assert.That(entry.Stats, Is.EqualTo(stats));
        Assert.That(entry.EnergyDepleted, Is.True);
        var client = new ShipRuntime();
        Assert.That(client.Confirm(entry.Revision, entry.Current, entry.Behaviours, entry.FactionId, entry.Conditions,
            entry.Stats, entry.EnergyCurrent, entry.EnergyDepleted, entry.ShieldProtectionAvailable, entry.ShieldDowntimeDeadline,
            entry.AuthoritativeTick, entry.ConfigurationRevision, entry.AfterburnerActive, 0, entry.InstalledShipConfiguration), Is.True);
        Assert.That(client.AfterburnerActive, Is.True);
        Assert.That(client.EnergyConsumption, Is.EqualTo(17));
        Assert.That(client.EnergyDepleted, Is.True);
        Assert.That(client.ResolvedShipStats, Is.EqualTo(stats));
        Assert.Throws<ArgumentException>(() => new ShipRuntime().Confirm(entry.Revision, entry.Current,
            entry.Behaviours, entry.FactionId, entry.Conditions, entry.Stats, entry.EnergyCurrent, entry.EnergyDepleted,
            entry.ShieldProtectionAvailable, entry.ShieldDowntimeDeadline, entry.AuthoritativeTick, entry.ConfigurationRevision, false, 0, entry.InstalledShipConfiguration));
        foreach (var mode in new[] { "flagType", "flagDemand", "demand", "negative", "nonfinite", "noEngine", "overflow", "statsLength", "rowLength" })
        {
            var row = GameplaySnapshotCodec.Encode(entity, host.CaptureForSync());
            var values = row[6].AsFloat64Array();
            if (mode == "flagType") row[12] = true;
            else if (mode == "flagDemand") row[12] = row[12].AsInt32() & ~4;
            else if (mode == "demand") values[13] = 0;
            else if (mode == "negative") values[13] = -1;
            else if (mode == "nonfinite") values[13] = double.NaN;
            else if (mode == "noEngine") { values[13] = 0; row[7] = 8; }
            else if (mode == "overflow") { values[11] = double.MaxValue; values[13] = double.MaxValue; }
            else if (mode == "statsLength") values = values[..13];
            else if (mode == "rowLength") row.RemoveAt(14);
            row[6] = values;
            Assert.That(GameplaySnapshotCodec.TryDecode(new() { row }, definitions, out var rejected), Is.False, mode);
            Assert.That(rejected, Is.Empty, mode);
        }
        host.SetAfterburner(false);
        host.AdvanceResources(2);
        Assert.That(GameplaySnapshotCodec.TryDecode(new() { GameplaySnapshotCodec.Encode(entity, host.CaptureForSync()) }, definitions, out decoded), Is.True);
        entry = decoded[0];
        Assert.That(client.Confirm(entry.Revision, entry.Current, entry.Behaviours, entry.FactionId, entry.Conditions,
            entry.Stats, entry.EnergyCurrent, entry.EnergyDepleted, entry.ShieldProtectionAvailable, entry.ShieldDowntimeDeadline,
            entry.AuthoritativeTick, entry.ConfigurationRevision, entry.AfterburnerActive, 0, entry.InstalledShipConfiguration), Is.True);
        Assert.That(client.AfterburnerActive, Is.False);
        Assert.That(client.EnergyConsumption, Is.EqualTo(8));
        Assert.That(client.EnergyDepleted, Is.False);
        Assert.That(client.ResolvedShipStats, Is.EqualTo(stats));
    }
}
