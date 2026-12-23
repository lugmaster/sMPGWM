using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests;

public sealed class RuntimeStatModifierTests
{
    private static ResolvedShipStats Equipment => new(200, 300, 2, 100, 150, 10, 20,
        100, 1000, 2000, 100, 120, 60, 100);

    [Test]
    public void SourceReplacementUpdatesResourcesAndMovementWithoutRefilling()
    {
        using var ship = new ShipRuntime();
        ship.ApplyTestStats(Equipment, 1);
        ship.InitializeResources();
        for (var tick = 1; tick <= 60; tick++) ship.AdvanceResources(tick);
        var source = new StatContributionSource(StatContributionKind.Player, 1);
        var revision = ship.Revision;
        var configurationRevision = ship.ConfigurationRevision;
        var notifications = 0;
        ship.Changed += () => notifications++;

        ship.SetStatModifiers(source, new StatModifier[]
        {
            new(ShipStat.Speed, StatModifierOperation.Increased, .25),
            new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, -60),
            new(ShipStat.EnergyStorage, StatModifierOperation.Flat, -80)
        });

        Assert.That(ship.ResolvedShipStats.Speed, Is.EqualTo(250));
        Assert.That(ship.Shield, Is.EqualTo(new ResourceState(100, 40, 40)));
        Assert.That(ship.Energy, Is.EqualTo(new ResourceState(100, 20, 20)));
        Assert.That(ship.Revision, Is.EqualTo(revision + 1));
        Assert.That(ship.ConfigurationRevision, Is.EqualTo(configurationRevision + 1));
        Assert.That(notifications, Is.EqualTo(1));

        ship.SetStatModifiers(source, new StatModifier[]
        {
            new(ShipStat.Speed, StatModifierOperation.Increased, .5)
        });

        Assert.That(ship.ResolvedShipStats.Speed, Is.EqualTo(300));
        Assert.That(ship.Shield, Is.EqualTo(new ResourceState(100, 100, 40)));
        Assert.That(ship.Energy, Is.EqualTo(new ResourceState(100, 100, 20)));
        Assert.That(ship.RemoveStatModifiers(source), Is.True);
        Assert.That(ship.ResolvedShipStats, Is.EqualTo(Equipment));
        Assert.That(ship.Shield.Current, Is.EqualTo(40));
        Assert.That(ship.Energy.Current, Is.EqualTo(20));
        var removedRevision = ship.Revision;
        Assert.That(ship.RemoveStatModifiers(source), Is.False);
        Assert.That(ship.Revision, Is.EqualTo(removedRevision));
    }

    [Test]
    public void SupplyModifierImmediatelyUpdatesPowerConditionsAndMovementAvailability()
    {
        using var ship = new ShipRuntime();
        ship.ApplyTestStats(Equipment, 1);
        ship.InitializeResources();
        Assert.That(ship.TrySpendEnergy(ship.Energy.Capacity), Is.True);
        var source = new StatContributionSource(StatContributionKind.Player, 2);
        var configurationRevision = ship.ConfigurationRevision;

        ship.SetStatModifiers(source, new StatModifier[]
        {
            new(ShipStat.EnergyProduction, StatModifierOperation.Flat, -100)
        });

        Assert.That(ship.EnergyDepleted, Is.True);
        Assert.That(ship.Conditions, Does.Contain("energyDepleted"));
        Assert.That(ship.MovementAvailable, Is.False);
        Assert.That(ship.ShieldProtectionAvailable, Is.False);
        Assert.That(ship.ConfigurationRevision, Is.EqualTo(configurationRevision + 1));
        ship.RemoveStatModifiers(source);
        Assert.That(ship.EnergyDepleted, Is.False);
        Assert.That(ship.Conditions, Does.Not.Contain("energyDepleted"));
        Assert.That(ship.MovementAvailable, Is.True);
        Assert.That(ship.ShieldProtectionAvailable, Is.False);
        ship.AdvanceResources(1);
        Assert.That(ship.ShieldProtectionAvailable, Is.True);
        Assert.That(ship.ConfigurationRevision, Is.EqualTo(configurationRevision + 2));
    }

    [Test]
    public void RejectedModifierChangesLeaveStatsResourcesAndRevisionsUntouched()
    {
        using var ship = new ShipRuntime();
        ship.ApplyTestStats(Equipment, 1);
        ship.InitializeResources();
        var source = new StatContributionSource(StatContributionKind.Player, 3);
        ship.SetStatModifiers(source, new StatModifier[]
        {
            new(ShipStat.Speed, StatModifierOperation.Flat, 20)
        });
        var stats = ship.ResolvedShipStats;
        var shield = ship.Shield;
        var energy = ship.Energy;
        var revision = ship.Revision;
        var configurationRevision = ship.ConfigurationRevision;
        var notifications = 0;
        ship.Changed += () => notifications++;
        StatModifier[] modifiers = [new(ShipStat.Speed, StatModifierOperation.Increased, 1)];
        Assert.Catch<ArgumentException>(() => ship.SetStatModifiers(new(StatContributionKind.Player, 0), modifiers));
        Assert.Catch<ArgumentException>(() => ship.SetStatModifiers(new(StatContributionKind.Effect, 3), modifiers));
        Assert.Throws<InvalidOperationException>(() => ship.SetStatModifiers(source,
            [new(ShipStat.Speed, StatModifierOperation.Increased, double.MaxValue)]));

        Assert.That(ship.ResolvedShipStats, Is.EqualTo(stats));
        Assert.That(ship.Shield, Is.EqualTo(shield));
        Assert.That(ship.Energy, Is.EqualTo(energy));
        Assert.That(ship.Revision, Is.EqualTo(revision));
        Assert.That(ship.ConfigurationRevision, Is.EqualTo(configurationRevision));
        Assert.That(notifications, Is.Zero);
        ship.RemoveStatModifiers(source);
        Assert.That(ship.ResolvedShipStats, Is.EqualTo(Equipment));
    }

    [Test]
    public void RestoreRetainsPersonalModifiersAndSeparatelyRestoresTimedEffects()
    {
        var definitions = GameplayTestData.Load();
        using var abilities = new AbilityRuntime(definitions);
        using var original = new ShipRuntime();
        original.ApplyTestStats(Equipment, 1);
        original.InitializeResources();
        var source = new StatContributionSource(StatContributionKind.Player, 4);
        original.SetStatModifiers(source, new StatModifier[]
        {
            new(ShipStat.Speed, StatModifierOperation.Increased, .2),
            new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 25)
        });
        Assert.That(abilities.Cast("shieldCapacityBoost", new(original, original, 0), 0),
            Is.EqualTo(AbilityActivationResult.Accepted));
        var saved = original.CaptureState();
        using var restored = new ShipRuntime();
        restored.ApplyTestStats(Equipment, 1);
        restored.RestoreState(saved, definitions);

        Assert.That(restored.ResolvedShipStats, Is.EqualTo(original.ResolvedShipStats));
        Assert.That(restored.Shield, Is.EqualTo(original.Shield));
        Assert.That(restored.Energy, Is.EqualTo(original.Energy));
        Assert.That(restored.ActiveBehaviours, Is.EqualTo(original.ActiveBehaviours));
        restored.Expire(restored.ActiveBehaviours[0].Deadline);
        Assert.That(restored.ResolvedShipStats.Speed, Is.EqualTo(240));
        Assert.That(restored.ResolvedShipStats.ShieldCapacity, Is.EqualTo(125));
        Assert.That(restored.RemoveStatModifiers(source), Is.True);
        Assert.That(restored.ResolvedShipStats, Is.EqualTo(Equipment));
        Assert.That(original.ResolvedShipStats.Speed, Is.EqualTo(240));
        Assert.That(original.ActiveBehaviours, Has.Count.EqualTo(1));
    }

    [Test]
    public void FixedPenetrationPreservesTheConfiguredValueAcrossUpgradesAndShipEffects()
    {
        var definitions = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "damage_sources.yml") return;
            var source = GameplayTestData.Find((JArray)document["DamageSources"]!, "kinetic");
            source["ArmorPenetrationPercent"] = 12;
            source["AllowArmorPenetrationModifiers"] = false;
        });
        var weapon = (WeaponItemDefinition)definitions.Items.GetById("vulcan_mk2");
        var modifier = definitions.Modifiers.GetById("armor_penetration_flat");
        Assert.That(EquipmentUpgradeRules.IsCompatible(weapon, modifier, definitions), Is.False);
        using var ship = ShipRuntimeFixture.WithCombatSystems();
        ship.SetStatModifiers(new(StatContributionKind.Player, 1),
            [new(ShipStat.WeaponArmorPenetration, StatModifierOperation.Flat, -5)]);
        Assert.That(ship.ResolveWeaponValues(weapon).ArmorPenetrationPercent, Is.EqualTo(12));
    }

    [Test]
    public void ConfirmedEffectsExplainHostTotalsAndResolveWeaponValuesOnceThroughExpiry()
    {
        var definitions = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "behaviour_definitions.yml") return;
            var boost = GameplayTestData.Find((JArray)document["BehaviourDefinitions"]!, "shieldCapacityBoost");
            var modifiers = (JArray)boost["Modifiers"]!;
            modifiers.Insert(0, new JObject
            {
                ["StatId"] = "weapon_damage", ["ValueKind"] = "Value",
                ["Operation"] = "AddBaselineFraction", ["Value"] = .5
            });
            modifiers.Add(new JObject
            {
                ["StatId"] = "armor_penetration", ["ValueKind"] = "Value",
                ["Operation"] = "AddFlat", ["Value"] = 5
            });
            modifiers.Add(new JObject
            {
                ["StatId"] = "shield_damage", ["ValueKind"] = "Value",
                ["Operation"] = "AddFlat", ["Value"] = 5
            });
        });
        using var abilities = new AbilityRuntime(definitions);
        using var host = ShipRuntimeFixture.WithCombatSystems();
        using var replica = new ShipRuntime();
        var weapon = (WeaponItemDefinition)definitions.Items.GetById("vulcan_mk1");
        var heavy = (WeaponItemDefinition)definitions.Items.GetById("hercules_mk1");
        var rocket = (WeaponItemDefinition)definitions.Items.GetById("rocket_launcher_mk1");
        var original = host.ResolveWeaponValues(weapon);

        void Confirm()
        {
            Assert.That(replica.Confirm(host.Revision, host.Shield.Current, host.ActiveBehaviours,
                host.FactionId, host.Conditions, host.ResolvedShipStats, host.Energy.Current, host.EnergyDepleted,
                host.ShieldProtectionAvailable, host.ShieldDowntimeDeadline, host.AuthoritativeTick,
                host.ConfigurationRevision, host.AfterburnerActive, host.Health.Current, host.InstalledShipConfiguration,
                host.AbilityCooldowns, host.ToolEnergyConsumption, definitions.AbilityDefinitions), Is.True);
        }

        var revision = replica.StatSourceRevision;
        Assert.That(abilities.Cast("shieldCapacityBoost", new(host, host, 0), 0),
            Is.EqualTo(AbilityActivationResult.Accepted));
        Confirm();
        Assert.That(replica.StatSourceRevision, Is.GreaterThan(revision));
        Assert.That(replica.ActiveBehaviours, Is.EqualTo(host.ActiveBehaviours));
        Assert.That(replica.ExplainStat(ShipStat.ShieldCapacity).Modifiers,
            Is.EqualTo(host.ExplainStat(ShipStat.ShieldCapacity).Modifiers));
        Assert.That(replica.ExplainStat(ShipStat.ShieldCapacity).EffectiveValue, Is.EqualTo(100));
        Assert.That(replica.ExplainStat(ShipStat.WeaponDamage).Modifiers, Has.Count.EqualTo(1));
        Assert.That(replica.ResolveWeaponValues(weapon), Is.EqualTo(host.ResolveWeaponValues(weapon)));
        Assert.That(replica.ResolveWeaponValues(weapon).Damage, Is.EqualTo(original.Damage * 1.5));
        Assert.That(replica.ResolveWeaponValues(weapon).ArmorPenetrationPercent, Is.EqualTo(5));
        Assert.That(replica.ResolveWeaponValues(weapon).ShieldDamageMultiplier, Is.EqualTo(1.05));
        var shot = host.ResolveWeaponValues(heavy).DamageRequest;
        Assert.That(shot.ArmorPenetrationPercent, Is.EqualTo(20));
        Assert.That(shot.ShieldDamageMultiplier, Is.EqualTo(.85).Within(1e-12));
        Assert.That(replica.ResolveWeaponValues(heavy).DamageRequest, Is.EqualTo(shot));
        var explosive = host.ResolveWeaponValues(rocket).DamageRequest;
        Assert.That(explosive.ArmorPenetrationPercent, Is.Zero);
        Assert.That(explosive.ShieldDamageMultiplier, Is.EqualTo(.85).Within(1e-12));
        Assert.That(replica.ResolveWeaponValues(rocket).DamageRequest, Is.EqualTo(explosive));

        revision = replica.StatSourceRevision;
        host.SetHealthCurrent(75);
        Confirm();
        Assert.That(replica.StatSourceRevision, Is.EqualTo(revision));
        Assert.That(replica.ExplainStat(ShipStat.ShieldCapacity).Modifiers, Has.Count.EqualTo(1));
        Assert.That(replica.ResolvedShipStats, Is.EqualTo(host.ResolvedShipStats));
        Assert.That(host.Expire(host.ActiveBehaviours[0].Deadline), Is.True);
        Confirm();
        Assert.That(replica.StatSourceRevision, Is.GreaterThan(revision));
        Assert.That(replica.ExplainStat(ShipStat.ShieldCapacity).Modifiers, Is.Empty);
        Assert.That(replica.ResolveWeaponValues(weapon), Is.EqualTo(original));
        Assert.That(replica.ResolveWeaponValues(heavy).ArmorPenetrationPercent, Is.EqualTo(15));
        Assert.That(replica.ResolveWeaponValues(heavy).ShieldDamageMultiplier, Is.EqualTo(.8));
        Assert.That(shot.ArmorPenetrationPercent, Is.EqualTo(20));
        Assert.That(shot.ShieldDamageMultiplier, Is.EqualTo(.85).Within(1e-12));
    }

    [Test]
    public void ReplicaConfirmationReplacesLocalContributionsWithResolvedHostValues()
    {
        using var host = new ShipRuntime();
        host.ApplyTestStats(Equipment, 1);
        host.InitializeResources();
        var source = new StatContributionSource(StatContributionKind.Player, 5);
        host.SetStatModifiers(source, new StatModifier[]
        {
            new(ShipStat.Speed, StatModifierOperation.Increased, .5),
            new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 20)
        });
        using var replica = new ShipRuntime();
        replica.SetStatModifiers(source, new StatModifier[]
        {
            new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 100)
        });

        Assert.That(replica.Confirm(host.Revision, host.Shield.Current,
            host.ActiveBehaviours, host.FactionId, host.Conditions, host.ResolvedShipStats, host.Energy.Current,
            host.EnergyDepleted, host.ShieldProtectionAvailable, host.ShieldDowntimeDeadline,
            host.AuthoritativeTick, host.ConfigurationRevision, host.AfterburnerActive, host.Health.Current, host.InstalledShipConfiguration), Is.True);

        Assert.That(replica.ResolvedShipStats, Is.EqualTo(host.ResolvedShipStats));
        Assert.That(replica.Shield.Capacity, Is.EqualTo(120));
        Assert.That(replica.RemoveStatModifiers(source), Is.False);
        Assert.That(replica.ResolvedShipStats, Is.EqualTo(host.ResolvedShipStats));
    }

    [Test]
    public void EquipmentReplacementRetainsSourcesWithoutApplyingMultipliersTwice()
    {
        using var ship = new ShipRuntime();
        ship.ApplyTestStats(Equipment, 1);
        ship.InitializeResources();
        var pilot = new StatContributionSource(StatContributionKind.Player, 6);
        var component = new StatContributionSource(StatContributionKind.Component, 7);
        ship.SetStatModifiers(pilot, new StatModifier[]
        {
            new(ShipStat.Speed, StatModifierOperation.Increased, .25)
        });
        ship.SetStatModifiers(component, new StatModifier[]
        {
            new(ShipStat.Speed, StatModifierOperation.More, .1)
        });
        Assert.That(ship.ResolvedShipStats.Speed, Is.EqualTo(275).Within(.001));

        ship.ApplyTestStats(Equipment with { Speed = 320 }, 1);
        Assert.That(ship.BaseStats.Speed, Is.EqualTo(320));
        Assert.That(ship.ResolvedShipStats.Speed, Is.EqualTo(440).Within(.001));
        ship.ApplyTestStats(Equipment, 1);
        Assert.That(ship.ResolvedShipStats.Speed, Is.EqualTo(275).Within(.001));
        ship.RemoveStatModifiers(component);
        Assert.That(ship.ResolvedShipStats.Speed, Is.EqualTo(250));
        ship.RemoveStatModifiers(pilot);
        Assert.That(ship.ResolvedShipStats, Is.EqualTo(Equipment));
    }

    [Test]
    public void ReapplyingIdenticalSourceDoesNotPublishOrAdvanceRevisions()
    {
        using var ship = new ShipRuntime();
        ship.ApplyTestStats(Equipment, 1);
        ship.InitializeResources();
        var source = new StatContributionSource(StatContributionKind.Player, 8);
        ship.SetStatModifiers(source, new StatModifier[]
        {
            new(ShipStat.Speed, StatModifierOperation.Increased, .25),
            new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 20)
        });
        var revision = ship.Revision;
        var configurationRevision = ship.ConfigurationRevision;
        var notifications = 0;
        ship.Changed += () => notifications++;

        ship.SetStatModifiers(source, new StatModifier[]
        {
            new(ShipStat.Speed, StatModifierOperation.Increased, .25),
            new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 20)
        });

        Assert.That(ship.ResolvedShipStats.Speed, Is.EqualTo(250));
        Assert.That(ship.Shield.Capacity, Is.EqualTo(120));
        Assert.That(ship.Revision, Is.EqualTo(revision));
        Assert.That(ship.ConfigurationRevision, Is.EqualTo(configurationRevision));
        Assert.That(notifications, Is.Zero);
    }

    [TestCase("effect")]
    [TestCase("modifier")]
    public void InvalidSavedSourceDoesNotPartiallyRestoreModifiersOrTimedEffects(string invalid)
    {
        var definitions = GameplayTestData.Load();
        using var abilities = new AbilityRuntime(definitions);
        using var original = new ShipRuntime();
        original.ApplyTestStats(Equipment, 1);
        original.InitializeResources();
        original.SetStatModifiers(new(StatContributionKind.Player, 9), new StatModifier[]
        {
            new(ShipStat.Speed, StatModifierOperation.Flat, 30)
        });
        Assert.That(abilities.Cast("shieldCapacityBoost", new(original, original, 0), 0),
            Is.EqualTo(AbilityActivationResult.Accepted));
        var valid = original.CaptureState();
        var rejectedSource = new StatContributionSource(
            invalid == "effect" ? StatContributionKind.Effect : StatContributionKind.Player, 10);
        var rejected = valid with
        {
            StatSources = new[]
            {
                new StatModifierSourceState(rejectedSource, new StatModifier[]
                {
                    new(ShipStat.Speed, StatModifierOperation.Flat, invalid == "modifier" ? double.NaN : 10)
                })
            }
        };
        using var target = new ShipRuntime();
        target.ApplyTestStats(Equipment, 1);
        target.SetStatModifiers(new(StatContributionKind.Component, 11), new StatModifier[]
        {
            new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 10)
        });
        target.SetShieldCurrent(17);
        var stats = target.ResolvedShipStats;
        var shield = target.Shield;
        var revision = target.Revision;
        var configurationRevision = target.ConfigurationRevision;
        var notifications = 0;
        target.Changed += () => notifications++;

        Assert.Catch<ArgumentException>(() => target.RestoreState(rejected, definitions));

        Assert.That(target.ResolvedShipStats, Is.EqualTo(stats));
        Assert.That(target.Shield, Is.EqualTo(shield));
        Assert.That(target.Revision, Is.EqualTo(revision));
        Assert.That(target.ConfigurationRevision, Is.EqualTo(configurationRevision));
        Assert.That(target.ActiveBehaviours, Is.Empty);
        Assert.That(notifications, Is.Zero);
        target.RestoreState(valid, definitions);
        Assert.That(target.ResolvedShipStats, Is.EqualTo(original.ResolvedShipStats));
        Assert.That(target.ActiveBehaviours, Is.EqualTo(original.ActiveBehaviours));
    }
}
