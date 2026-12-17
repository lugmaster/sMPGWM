using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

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
        using var host = ShipRuntimeFixture.WithCombatSystems();
        host.SetFaction(1);
        using var enemy = new ShipRuntime(100);
        enemy.SetFaction(2);
        var caster = ability == "disrupted" ? enemy : host;
        using var context = new TestWorldContext(authoritative: false);
        var world = context.GameWorld;
        using var publisher = new GameplayDeltaState();
        using var receiver = new GameplayDeltaReceiver();
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var replica = world.Players[1].ControlledShip!;
        string? Resolve(int index) => index == 1 ? replica.EntityId : null;
        using (var baseline = new Godot.Collections.Array { publisher.Encode(1, host.CaptureForSync())! })
            Assert.That(receiver.Apply(baseline, world, definitions, Resolve), Is.True);
        Assert.That(abilities.Cast(ability, new(caster, host, 0), 1), Is.EqualTo(AbilityActivationResult.Accepted));
        host.AdvanceResources(1);
        using (var changed = new Godot.Collections.Array { publisher.Encode(1, host.CaptureForSync())! })
            Assert.That(receiver.Apply(changed, world, definitions, Resolve), Is.True);
        AssertEffect(replica.ShipRuntime, ability);

        using var full = new Godot.Collections.Array { GameplaySnapshotCodec.Encode(replica.EntityId, host.CaptureForSync()) };
        Assert.That(GameplaySnapshotCodec.TryDecode(full, definitions, out var entries), Is.True);
        using var late = new ShipRuntime();
        var entry = entries[0];
        Assert.That(late.Confirm(entry.Revision, entry.Current, entry.Behaviours, entry.FactionId,
            entry.Conditions, entry.Stats, entry.EnergyCurrent, entry.EnergyDepleted,
            entry.ShieldProtectionAvailable, entry.ShieldDowntimeDeadline, entry.AuthoritativeTick,
            entry.ConfigurationRevision, entry.AfterburnerActive, entry.HealthCurrent, entry.InstalledShipConfiguration,
            entry.Cooldowns, entry.ToolEnergyConsumption, definitions.AbilityDefinitions), Is.True);
        AssertEffect(late, ability);

        host.Expire(expiration);
        host.AdvanceResources(expiration);
        using (var expired = new Godot.Collections.Array { publisher.Encode(1, host.CaptureForSync())! })
            Assert.That(receiver.Apply(expired, world, definitions, Resolve), Is.True);
        Assert.That(replica.ShipRuntime.ActiveBehaviours, Is.Empty);
        Assert.That(replica.ShipRuntime.Conditions, Does.Not.Contain("disrupted"));
        Assert.That(replica.ShipRuntime.MovementAvailable, Is.True);
        Assert.That(replica.ShipRuntime.WeaponsAvailable, Is.True);
        Assert.That(replica.ShipRuntime.ShieldProtectionAvailable, Is.True);
        Assert.That(replica.ShipRuntime.ResolvedShipStats.EnergyProduction, Is.EqualTo(20));
        Assert.That(replica.ShipRuntime.ExplainStat(ShipStat.EnergyProduction).Modifiers, Is.Empty);
        Assert.That(replica.ShipRuntime.IsAbilityOnCooldown(ability, new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), expiration), Is.EqualTo(ability != "disrupted"));
    }

    private static void AssertEffect(ShipRuntime runtime, string ability)
    {
        Assert.That(runtime.ActiveBehaviours, Has.Count.EqualTo(1));
        Assert.That(runtime.IsAbilityOnCooldown(ability, new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 1), Is.EqualTo(ability != "disrupted"));
        if (ability == "disrupted")
        {
            Assert.That(runtime.Conditions, Does.Contain("disrupted"));
            Assert.That(runtime.MovementAvailable, Is.False);
            Assert.That(runtime.WeaponsAvailable, Is.False);
            Assert.That(runtime.ShieldProtectionAvailable, Is.False);
        }
        else
        {
            Assert.That(runtime.ResolvedShipStats.EnergyProduction, Is.EqualTo(25));
            var breakdown = runtime.ExplainStat(ShipStat.EnergyProduction);
            Assert.That(breakdown.EffectiveValue, Is.EqualTo(25));
            Assert.That(breakdown.Modifiers, Has.Count.EqualTo(1));
            Assert.That(breakdown.Modifiers[0].Source, Is.EqualTo(new StatContributionSource(
                StatContributionKind.Effect, runtime.ActiveBehaviours[0].RuntimeId)));
            Assert.That(runtime.ActiveBehaviours[0].DefinitionId, Is.EqualTo(ability));
            Assert.That(runtime.MovementAvailable, Is.True);
            Assert.That(runtime.WeaponsAvailable, Is.True);
            Assert.That(runtime.ShieldProtectionAvailable, Is.True);
        }
    }
}
