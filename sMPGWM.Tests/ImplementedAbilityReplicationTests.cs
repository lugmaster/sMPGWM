using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class ImplementedAbilityReplicationTests
{
    [TestCase("disrupted", 91)]
    [TestCase("energyProductionSurge", 151)]
    public void EffectsAndExpirationReachExistingAndLateReplicas(string ability, long expiration)
    {
        var definitions = GameplayTestData.Load();
        using var abilities = new AbilityRuntime(definitions);
        using var host = new ShipRuntime(100);
        host.ApplyConfiguration(new ResolvedShipStats(100, 150, 1, 1, 1, 1, 0, 50, 5000, 0, 20, 5, 100)
            { HealthCapacity = 100 }, new(true, false, true, true, true, true, 1, 1));
        host.InitializeResources();
        host.Grants.SetSource("skill", new[] { ability });
        using var enemy = new ShipRuntime(100);
        enemy.SetFaction(2);
        enemy.Grants.SetSource("skill", new[] { ability });
        var caster = ability == "disrupted" ? enemy : host;
        var world = new GameWorld();
        using var publisher = new GameplayDeltaState();
        using var receiver = new GameplayDeltaReceiver();
        try
        {
            world.ApproveSpawn(1, PlayerStartupData.Create());
            var replica = world.Players[1].ControlledShip!;
            string? Resolve(int index) => index == 1 ? replica.EntityId : null;
            using (var baseline = new Godot.Collections.Array { publisher.Encode(1, host.CaptureForSync())! })
                Assert.That(receiver.Apply(baseline, world, definitions, Resolve), Is.True);
            Assert.That(abilities.Activate(ability, new(caster, host, 0), 1), Is.EqualTo(AbilityActivationResult.Accepted));
            host.AdvanceResources(1);
            using (var changed = new Godot.Collections.Array { publisher.Encode(1, host.CaptureForSync())! })
                Assert.That(receiver.Apply(changed, world, definitions, Resolve), Is.True);
            AssertEffect(replica.Runtime, ability);

            using var full = new Godot.Collections.Array { GameplaySnapshotCodec.Encode(replica.EntityId, host.CaptureForSync()) };
            Assert.That(GameplaySnapshotCodec.TryDecode(full, definitions, out var entries), Is.True);
            using var late = new ShipRuntime();
            var entry = entries[0];
            Assert.That(late.Confirm(entry.Revision, entry.Current, entry.Behaviours, entry.FactionId,
                entry.Conditions, entry.Stats, entry.EnergyCurrent, entry.EnergyDepleted,
                entry.ShieldProtectionAvailable, entry.ShieldDowntimeDeadline, entry.AuthoritativeTick,
                entry.ConfigurationRevision, entry.AfterburnerActive, entry.HealthCurrent, entry.Configuration,
                entry.Cooldowns), Is.True);
            AssertEffect(late, ability);

            host.Expire(expiration);
            host.AdvanceResources(expiration);
            using (var expired = new Godot.Collections.Array { publisher.Encode(1, host.CaptureForSync())! })
                Assert.That(receiver.Apply(expired, world, definitions, Resolve), Is.True);
            Assert.That(replica.Runtime.ActiveBehaviours, Is.Empty);
            Assert.That(replica.Runtime.Conditions, Does.Not.Contain("disrupted"));
            Assert.That(replica.Runtime.MovementAvailable && replica.Runtime.WeaponsAvailable &&
                replica.Runtime.ShieldProtectionAvailable, Is.True);
            Assert.That(replica.Runtime.Stats.EnergyProduction, Is.EqualTo(20));
            Assert.That(replica.Runtime.IsAbilityOnCooldown(ability, expiration), Is.EqualTo(ability != "disrupted"));
        }
        finally { world.Clear(); world.Free(); }
    }

    private static void AssertEffect(ShipRuntime runtime, string ability)
    {
        Assert.That(runtime.ActiveBehaviours, Has.Count.EqualTo(1));
        Assert.That(runtime.IsAbilityOnCooldown(ability, 1), Is.EqualTo(ability != "disrupted"));
        if (ability == "disrupted")
        {
            Assert.That(runtime.Conditions, Does.Contain("disrupted"));
            Assert.That(runtime.MovementAvailable || runtime.WeaponsAvailable || runtime.ShieldProtectionAvailable, Is.False);
        }
        else
        {
            Assert.That(runtime.Stats.EnergyProduction, Is.EqualTo(25));
            Assert.That(runtime.MovementAvailable && runtime.WeaponsAvailable && runtime.ShieldProtectionAvailable, Is.True);
        }
    }
}
