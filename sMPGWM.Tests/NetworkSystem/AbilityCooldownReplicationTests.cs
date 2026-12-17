using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class AbilityCooldownReplicationTests
{
    [Test]
    public void SnapshotAndEffectDeltaCarryCooldownAndExpiry()
    {
        var definitions = GameplayTestData.Load();
        using var host = new ShipRuntime(100);
        host.InitializeResources();
        using var publisher = new GameplayDeltaState();
        publisher.Encode(1, host.CaptureForSync());
        host.StartAbilityCooldown("raiseHealth", 180, 1);
        var delta = publisher.Encode(1, host.CaptureForSync())!;
        using var effects = delta[4].AsGodotArray();
        using var cooldowns = effects[2].AsGodotArray();
        Assert.That(cooldowns.Count, Is.EqualTo(1));
        using var snapshot = GameplaySnapshotCodec.Encode(Guid.NewGuid().ToString("N"), host.CaptureForSync());
        using var rows = new Godot.Collections.Array { snapshot };
        Assert.That(GameplaySnapshotCodec.TryDecode(rows, definitions, out var entries), Is.True);
        Assert.That(entries[0].Cooldowns, Is.EqualTo(host.AbilityCooldowns));
        using var replica = new ShipRuntime(100);
        var entry = entries[0];
        Assert.That(replica.Confirm(entry.Revision, entry.Current, entry.Behaviours, entry.FactionId,
            entry.Conditions, entry.Stats, entry.EnergyCurrent, entry.EnergyDepleted, entry.ShieldProtectionAvailable,
            entry.ShieldDowntimeDeadline, entry.AuthoritativeTick, entry.ConfigurationRevision,
            entry.AfterburnerActive, entry.HealthCurrent, entry.InstalledShipConfiguration, entry.Cooldowns), Is.True);
        Assert.That(replica.IsAbilityOnCooldown("raiseHealth", new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 179), Is.True);
        host.AdvanceResources(180);
        var expired = publisher.Encode(1, host.CaptureForSync())!;
        using var expiredEffects = expired[4].AsGodotArray();
        using var expiredCooldowns = expiredEffects[2].AsGodotArray();
        Assert.That(expiredCooldowns, Is.Empty);
    }

    [TestCase("unknown")]
    [TestCase("duplicate")]
    [TestCase("negative")]
    public void MalformedCooldownSnapshotIsRejected(string invalid)
    {
        var definitions = GameplayTestData.Load();
        using var host = new ShipRuntime(100);
        host.InitializeResources();
        host.StartAbilityCooldown("raiseHealth", 180, 1);
        using var snapshot = GameplaySnapshotCodec.Encode(Guid.NewGuid().ToString("N"), host.CaptureForSync());
        using var cooldowns = snapshot[17].AsGodotArray();
        using var first = cooldowns[0].AsGodotArray();
        using var duplicate = new Godot.Collections.Array { "raiseHealth", 200L };
        if (invalid == "duplicate") cooldowns.Add(duplicate);
        else if (invalid == "unknown") first[0] = "missing";
        else first[1] = -1L;
        using var rows = new Godot.Collections.Array { snapshot };
        Assert.That(GameplaySnapshotCodec.TryDecode(rows, definitions, out _), Is.False);
    }

    [Test]
    public void RevivalEffectDeltaUpdatesDeadReplicaButResourceOnlyRevivalIsRejected()
    {
        var definitions = GameplayTestData.Load();
        var world = new GameWorld();
        using var publisher = new GameplayDeltaState();
        using var receiver = new GameplayDeltaReceiver();
        using var host = new ShipRuntime(100);
        using var caster = new ShipRuntime(100);
        using var abilities = new AbilityRuntime(definitions);
        host.InitializeResources();
        caster.InitializeResources();
        host.SetFaction(7);
        caster.SetFaction(7);
        host.SetHealthCurrent(0);
        try
        {
            world.ApproveSpawn(1, PlayerStartupData.Create());
            var ship = world.Players[1].ControlledShip!;
            string? Resolve(int index) => index == 1 ? ship.EntityId : null;
            using var deadRows = new Godot.Collections.Array { publisher.Encode(1, host.CaptureForSync())! };
            Assert.That(receiver.Apply(deadRows, world, definitions, Resolve), Is.True);
            Assert.That(ship.ShipRuntime.IsAlive, Is.False);
            Assert.That(abilities.Cast("salvageDrones", new(caster, host, 0), 1), Is.EqualTo(AbilityActivationResult.Accepted));
            using var revivedRow = publisher.Encode(1, host.CaptureForSync())!.Duplicate(true);
            using var resourcesOnly = revivedRow.Duplicate(true);
            using var empty = new Godot.Collections.Array();
            resourcesOnly[4] = empty;
            using var invalidRows = new Godot.Collections.Array { resourcesOnly };
            Assert.That(receiver.Apply(invalidRows, world, definitions, Resolve), Is.False);
            Assert.That(ship.ShipRuntime.IsAlive, Is.False);
            using var revivedRows = new Godot.Collections.Array { revivedRow };
            Assert.That(receiver.Apply(revivedRows, world, definitions, Resolve), Is.True);
            Assert.That(ship.ShipRuntime.IsAlive, Is.True);
            Assert.That(ship.ShipRuntime.Health.Current, Is.EqualTo(50));
        }
        finally { world.Clear(); world.Free(); }
    }
}
