using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests;

public sealed class AbilityLifecycleTests
{
    private static ShipRuntime Ship(int faction, double production = 20)
    {
        var ship = new ShipRuntime(200);
        ship.ApplyConfiguration(new ResolvedShipStats(100, 150, 1, 1, 1, 1, 0, 50, 10, 20, 2000, production, 5, 100)
            { HealthCapacity = 200 }, new(true, false, true, true, true, 1));
        ship.SetFaction(faction);
        ship.InitializeResources();
        return ship;
    }

    [Test]
    public void ThreeInfectionsClampEverySecondAndExpiryDoesNotHeal()
    {
        using var runtime = new AbilityRuntime(GameplayTestData.Load());
        using var caster = Ship(1);
        using var target = Ship(2);
        for (var i = 0; i < 3; i++)
            Assert.That(runtime.Cast("infection", new(caster, target, 360000), 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(target.ResolvedShipStats.Speed, Is.EqualTo(85));
        Assert.That(target.ResolvedShipStats.AfterBurnerSpeed, Is.EqualTo(127.5));
        Assert.That(target.ResolvedShipStats.EnergyProduction, Is.EqualTo(17).Within(1e-8));
        double[] maximum = [200, 188, 176, 164, 160, 200];
        for (var tick = 1; tick <= 300; tick++)
        {
            target.CommitConfiguration(tick);
            target.AdvanceResources(tick);
            Assert.That(target.Health.Capacity, Is.EqualTo(maximum[tick / 60]).Within(1e-8));
        }
        Assert.That(target.Health.Current, Is.EqualTo(160).Within(1e-8));
        Assert.That(target.Conditions, Does.Not.Contain("infected"));
        Assert.That(target.ActiveBehaviours, Is.Empty);
    }

    [Test]
    public void InfectionLimitsApplyAcrossSourcesAndRecomputeAfterRestorePurgeAndExpiry()
    {
        var data = GameplayTestData.Load();
        using var runtime = new AbilityRuntime(data);
        using var target = Ship(1);
        var ability = data.AbilityDefinitions.GetById("infection");
        var effect = data.Effects.GetById(ability.EffectId);
        void Infect(EffectSource source, long tick) =>
            Assert.That(runtime.Execute(target, effect, tick, runtime.NextIdentity(), null, 2,
                sourceId: source, ability: ability), Is.EqualTo(AbilityActivationResult.Accepted));

        for (var i = 0; i < 5; i++) Infect(EffectSource.Runtime, 0);
        target.Expire(20);
        for (var i = 0; i < 3; i++) Infect(EffectSource.Weapon, 20);
        target.Expire(120);
        Assert.That(target.ActiveBehaviours, Has.Count.EqualTo(8));
        Assert.That(target.ResolvedShipStats.Speed, Is.EqualTo(75).Within(1e-8));
        Assert.That(target.ResolvedShipStats.AfterBurnerSpeed, Is.EqualTo(112.5).Within(1e-8));
        Assert.That(target.ResolvedShipStats.EnergyProduction, Is.EqualTo(15).Within(1e-8));
        Assert.That(target.Health.Capacity, Is.EqualTo(160).Within(1e-8));

        using var restored = new ShipRuntime(200);
        restored.ApplyConfiguration(target.BaseStats, target.InstalledShipConfiguration);
        restored.RestoreState(target.CaptureState(), data);
        Assert.That(restored.ResolvedShipStats, Is.EqualTo(target.ResolvedShipStats));
        Assert.That(runtime.Cast("purge", new(restored, restored, 0), 120), Is.EqualTo(AbilityActivationResult.Accepted));
        target.Expire(300);
        foreach (var ship in new[] { restored, target })
        {
            Assert.That(ship.ActiveBehaviours, Has.Count.EqualTo(3));
            Assert.That(ship.ResolvedShipStats.Speed, Is.EqualTo(85).Within(1e-8));
            Assert.That(ship.ResolvedShipStats.AfterBurnerSpeed, Is.EqualTo(127.5).Within(1e-8));
            Assert.That(ship.ResolvedShipStats.EnergyProduction, Is.EqualTo(17).Within(1e-8));
            foreach (var stack in ship.ActiveBehaviours)
            {
                Assert.That(stack.SourceId, Is.EqualTo(EffectSource.Weapon));
                Assert.That(stack.Deadline, Is.EqualTo(320));
            }
        }
        Assert.That(restored.Health.Capacity, Is.EqualTo(188).Within(1e-8));
        Assert.That(restored.Health.Current, Is.EqualTo(160).Within(1e-8));
        restored.Expire(320);
        Assert.That(restored.ResolvedShipStats, Is.EqualTo(restored.BaseStats));
    }

    [Test]
    public void ModdedCapsApplyToEachModifierSeparatelyAndLeaveOtherBehavioursAlone()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "behaviour_definitions.yml") return;
            var infection = GameplayTestData.Find((JArray)document["BehaviourDefinitions"]!, "infection");
            infection.Remove("PeriodicAccumulator");
            var modifiers = (JArray)infection["Modifiers"]!;
            modifiers[0]["MaxPerTarget"] = 0.075;
            modifiers[1]["MaxPerTarget"] = 0.1;
            ((JObject)modifiers[2]).Remove("MaxPerTarget");
        });
        using var runtime = new AbilityRuntime(data);
        using var caster = Ship(1);
        using var target = Ship(2);
        var cast = new AbilityActivationContext(caster, target, 0);
        Assert.That(runtime.Cast("energyProductionPenalty", cast, 0), Is.EqualTo(AbilityActivationResult.Accepted));
        for (var i = 0; i < 3; i++)
            Assert.That(runtime.Cast("infection", cast, i * 10), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(target.ResolvedShipStats.Speed, Is.EqualTo(92.5).Within(1e-8));
        Assert.That(target.ResolvedShipStats.AfterBurnerSpeed, Is.EqualTo(135).Within(1e-8));
        Assert.That(target.ResolvedShipStats.EnergyProduction, Is.EqualTo(12).Within(1e-8));
        target.Expire(300);
        Assert.That(target.ResolvedShipStats.Speed, Is.EqualTo(92.5).Within(1e-8));
        target.Expire(310);
        Assert.That(target.ResolvedShipStats.Speed, Is.EqualTo(95).Within(1e-8));
    }

    [Test]
    public void StaggeredStacksReplaceOldestAndPurgeRemovesAllRestoredStacksWithoutHealing()
    {
        var data = GameplayTestData.Load();
        using var runtime = new AbilityRuntime(data);
        using var caster = Ship(1);
        using var other = Ship(3);
        using var target = Ship(2);
        for (var i = 0; i < 6; i++)
        {
            target.Expire(i * 30);
            Assert.That(runtime.CastRuntime("psionic_runtime_infection", new(i % 2 == 0 ? caster : other, target, 0), i * 30),
                Is.EqualTo(AbilityActivationResult.Accepted));
        }
        Assert.That(target.ActiveBehaviours, Has.Count.EqualTo(5));
        Assert.That(target.ActiveBehaviours[0].RuntimeId, Is.EqualTo(2));
        target.Expire(240);
        Assert.That(target.Health.Capacity, Is.EqualTo(160).Within(1e-8));
        using var restored = new ShipRuntime(200);
        restored.ApplyConfiguration(target.BaseStats, target.InstalledShipConfiguration);
        restored.RestoreState(target.CaptureState(), data);
        Assert.That(restored.ActiveBehaviours, Is.EqualTo(target.ActiveBehaviours));
        Assert.That(restored.Health, Is.EqualTo(target.Health));
        Assert.That(runtime.Cast("purge", new(restored, restored, 0), 240), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(restored.ActiveBehaviours, Is.Empty);
        Assert.That(restored.Health.Capacity, Is.EqualTo(200).Within(1e-8));
        Assert.That(restored.Health.Current, Is.EqualTo(160).Within(1e-8));
        Assert.That(restored.Conditions, Does.Not.Contain("infected"));
    }

    [Test]
    public void ImmunitySuppressesContributionsAndInvulnerabilitySkipsOnlyItsTick()
    {
        var data = GameplayTestData.Load();
        using var runtime = new AbilityRuntime(data);
        using var caster = Ship(1);
        using var target = Ship(2);
        var context = new AbilityActivationContext(caster, target, 0);
        runtime.Cast("infection", context, 0);
        target.Expire(60);
        var immunity = data.Conditions.GetById("infectionImmune");
        target.SetCondition(immunity, true);
        Assert.That(target.Health.Capacity, Is.EqualTo(200));
        Assert.That(target.ResolvedShipStats.Speed, Is.EqualTo(100));
        Assert.That(target.Conditions, Does.Contain("infected"));
        Assert.That(runtime.Cast("infection", context, 75), Is.EqualTo(AbilityActivationResult.BlockedByCondition));
        target.Expire(120);
        target.SetCondition(immunity, false);
        var invulnerable = data.Conditions.GetById("invulnerable");
        target.SetCondition(invulnerable, true);
        target.Expire(180);
        target.SetCondition(invulnerable, false);
        Assert.That(target.Health.Capacity, Is.EqualTo(196));
        target.Expire(240);
        Assert.That(target.Health.Capacity, Is.EqualTo(192));
        target.Expire(300);
        Assert.That(target.Health.Capacity, Is.EqualTo(200));
    }

    [Test]
    public void PurgeOnlyClearsRuntimeBehavioursFromAnAllyWithoutRestoringEnergy()
    {
        var data = GameplayTestData.Load();
        using var runtime = new AbilityRuntime(data);
        using var ship = Ship(1);
        using var enemy = Ship(2);
        using var ally = Ship(1);
        var self = new AbilityActivationContext(ship, ship, 0);
        Assert.That(runtime.Cast("onDeathFailSafe", self, 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(runtime.Cast("shieldCapacityBoost", self, 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(runtime.Cast("energyProductionPenalty", new(enemy, ship, 0), 0), Is.EqualTo(AbilityActivationResult.Accepted));
        const string id = "energyStorageMalfunction";
        Assert.That(data.AbilityDefinitions.TryGetBehaviour(id, out var drain), Is.True);
        var source = new BehaviourSource(BehaviourSourceKind.Cloud, data.Behaviours.GetIndexById(id) + 1);
        Assert.That(ship.ApplyBehaviour(drain, 0, runtime.NextIdentity(), out _, source, sourceId: EffectSource.Runtime), Is.True);
        Assert.That(ship.Energy.Capacity, Is.EqualTo(50));
        Assert.That(runtime.CastRuntime("psionic_runtime_infection", new(enemy, ship, 0), 1), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(runtime.Cast("disrupted", new(enemy, ship, 0), 1), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(runtime.Cast("purge", self, 2), Is.EqualTo(AbilityActivationResult.BlockedByCondition));
        var energy = ship.Energy.Current;
        Assert.That(runtime.Cast("purge", new(ally, ship, 0), 2), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.ActiveBehaviours, Has.Count.EqualTo(4));
        Assert.That(ship.ActiveBehaviours[0].DefinitionId, Is.EqualTo("onDeathFailSafe"));
        Assert.That(ship.ActiveBehaviours[1].DefinitionId, Is.EqualTo("shieldCapacityBoost"));
        Assert.That(ship.ActiveBehaviours[2].DefinitionId, Is.EqualTo("energyProductionPenalty"));
        Assert.That(ship.Energy.Current, Is.EqualTo(energy));
        Assert.That(ship.Energy.Capacity, Is.EqualTo(100));
        Assert.That(ship.Conditions, Does.Not.Contain("malfunctioning"));
        Assert.That(ship.Conditions, Does.Not.Contain("infected"));
        Assert.That(ship.Conditions, Does.Contain("disrupted"));
        Assert.That(ship.MovementAvailable, Is.False);
    }

    [Test]
    public void PurgeKeepsOrdinaryInfectionStacksAndTheirAccumulatedPenalties()
    {
        var data = GameplayTestData.Load();
        using var runtime = new AbilityRuntime(data);
        using var enemy = Ship(2);
        using var ship = Ship(1);
        var cast = new AbilityActivationContext(enemy, ship, 0);
        Assert.That(runtime.Cast("infection", cast, 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(runtime.CastRuntime("psionic_runtime_infection", cast, 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(runtime.Cast("infection", cast, 0), Is.EqualTo(AbilityActivationResult.Accepted));
        ship.Expire(60);
        var first = ship.ActiveBehaviours[0];
        var last = ship.ActiveBehaviours[2];
        Assert.That(ship.Health.Capacity, Is.EqualTo(188).Within(1e-8));
        Assert.That(runtime.Cast("purge", new(ship, ship, 0), 61), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.ActiveBehaviours, Is.EqualTo(new[] { first, last }));
        Assert.That(ship.Health.Capacity, Is.EqualTo(192).Within(1e-8));
        Assert.That(ship.Health.Current, Is.EqualTo(188).Within(1e-8));
        Assert.That(ship.Conditions, Does.Contain("infected"));
    }

    [TestCase(true, 40, 90)]
    [TestCase(false, 40, 110)]
    [TestCase(true, 100, 0)]
    public void PurgePreservesOnlyUnexpiredNonRuntimeDisruptionAfterRefreshAndRestore(
        bool ordinaryFirst, long purgeTick, long expectedDeadline)
    {
        var data = GameplayTestData.Load();
        using var runtime = new AbilityRuntime(data);
        using var ship = Ship(1);
        using var ally = Ship(1);
        Assert.That(data.AbilityDefinitions.TryGetBehaviour("disrupted", out var disrupted), Is.True);
        void Apply(long tick, bool psionic) =>
            Assert.That(ship.ApplyBehaviour(disrupted, tick, runtime.NextIdentity(), out _, faction: psionic ? 2 : 3,
                sourceId: psionic ? EffectSource.Runtime : EffectSource.Weapon,
                ability: data.AbilityDefinitions.GetById("disrupted")), Is.True);
        Apply(0, !ordinaryFirst);
        Apply(20, ordinaryFirst);
        Apply(30, true);
        ship.Expire(purgeTick);
        using var restored = new ShipRuntime(200);
        restored.ApplyConfiguration(ship.BaseStats, ship.InstalledShipConfiguration);
        restored.RestoreState(ship.CaptureState(), data);
        Assert.That(restored.ActiveBehaviours, Has.Count.EqualTo(expectedDeadline == 0 ? 1 : 2));
        Assert.That(restored.ActiveBehaviours[ordinaryFirst && expectedDeadline > 0 ? 1 : 0].Deadline, Is.EqualTo(120));
        Assert.That(runtime.Cast("purge", new(ally, restored, 0), purgeTick), Is.EqualTo(AbilityActivationResult.Accepted));
        if (expectedDeadline > 0)
        {
            var remaining = restored.ActiveBehaviours[0];
            Assert.That(remaining.Deadline, Is.EqualTo(expectedDeadline));
            Assert.That(remaining.Faction, Is.EqualTo(3));
            Assert.That(remaining.SourceId, Is.EqualTo(EffectSource.Weapon));
            Assert.That(restored.MovementAvailable, Is.False);
            restored.Expire(expectedDeadline);
        }
        Assert.That(restored.ActiveBehaviours, Is.Empty);
        Assert.That(restored.MovementAvailable, Is.True);
    }

    [Test]
    public void PurgeAutomaticallyIncludesBuffsFromNewRuntimeEffectChains()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "psionic_runtime.yml")
            {
                var items = (JArray)document["Items"]!;
                var item = (JObject)GameplayTestData.Find(items, "psionic_runtime_infection").DeepClone();
                item["Id"] = "new_program";
                item["Abilities"]![0]!["AbilityId"] = "onDeathFailSafe";
                items.Add(item);
            }
            if (file == "behaviour_definitions.yml")
            {
                var buff = GameplayTestData.Find((JArray)document["BehaviourDefinitions"]!, "onDeathFailSafe");
                buff["OnApplyEffectId"] = "miningEfficiencyBoost";
            }
        });
        using var runtime = new AbilityRuntime(data);
        using var ship = Ship(1);
        using var enemy = Ship(2);
        var self = new AbilityActivationContext(ship, ship, 0);
        Assert.That(runtime.CastRuntime("new_program", self, 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(runtime.CastRuntime("psionic_runtime_infection", new(enemy, ship, 0), 1), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.ActiveBehaviours, Has.Count.EqualTo(3));
        Assert.That(runtime.Cast("purge", self, 2), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.ActiveBehaviours, Is.Empty);
        Assert.That(runtime.Cast("onDeathFailSafe", self, 3), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(runtime.Cast("purge", self, 4), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.ActiveBehaviours, Has.Count.EqualTo(2));
    }

    [Test]
    public void ShieldRechargeRespectsDowntime()
    {
        using var runtime = new AbilityRuntime(GameplayTestData.Load());
        using var ship = Ship(1);
        var self = new AbilityActivationContext(ship, ship, 0);
        Assert.That(runtime.Cast("shieldRecharge", self, 3), Is.EqualTo(AbilityActivationResult.ShieldUnavailable));
        ship.SetShieldCurrent(0);
        var deadline = ship.ShieldDowntimeDeadline;
        Assert.That(runtime.Cast("shieldRecharge", self, deadline - 1), Is.EqualTo(AbilityActivationResult.ShieldUnavailable));
        ship.Expire(deadline);
        Assert.That(runtime.Cast("shieldRecharge", self, deadline), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.Shield.Current, Is.EqualTo(25));
    }

    [Test]
    public void RemovalRequiresAMatchByDefaultAndHonoursModdedStackLimits()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "effect_definitions.yml") return;
            var removal = GameplayTestData.Find((JArray)document["EffectDefinitions"]!, "purge");
            removal.Remove("AllowEmpty");
            removal["MaxCount"] = 1;
        });
        using var runtime = new AbilityRuntime(data);
        using var ship = Ship(1);
        using var enemy = Ship(2);
        for (var tick = 1; tick <= 420; tick++) ship.AdvanceResources(tick);
        var self = new AbilityActivationContext(ship, ship, 0);
        var entry = data.Items.GetById("psionic_runtime_purge").Abilities[0];
        var before = ship.Revision;
        Assert.That(runtime.ActivateEntry(entry, self, 420, 10, null, 0), Is.EqualTo(AbilityActivationResult.BlockedByCondition));
        Assert.That(ship.Revision, Is.EqualTo(before));
        Assert.That(ship.Energy.Current, Is.EqualTo(100));
        Assert.That(ship.Deadline(entry.AbilityId, 10), Is.Zero);
        Assert.That(runtime.CastRuntime("psionic_runtime_infection", new(enemy, ship, 0), 421), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(runtime.CastRuntime("psionic_runtime_infection", new(enemy, ship, 0), 422), Is.EqualTo(AbilityActivationResult.Accepted));
        var newest = ship.ActiveBehaviours[1];
        Assert.That(runtime.ActivateEntry(entry, self, 423, 10, null, 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.ActiveBehaviours, Is.EqualTo(new[] { newest }));
        Assert.That(ship.Conditions, Does.Contain("infected"));
    }

    [Test]
    public void PurgeOnACleanShipStillConsumesEnergyAndStartsCooldown()
    {
        var data = GameplayTestData.Load();
        using var runtime = new AbilityRuntime(data);
        using var ship = Ship(1);
        for (var tick = 1; tick <= 420; tick++) ship.AdvanceResources(tick);
        var self = new AbilityActivationContext(ship, ship, 0);
        var purge = data.Items.GetById("psionic_runtime_purge").Abilities[0];
        Assert.That(ship.Energy.Current, Is.EqualTo(100));
        Assert.That(ship.ActiveBehaviours, Is.Empty);
        Assert.That(runtime.ActivateEntry(purge, self, 420, 10, null, 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.Energy.Current, Is.EqualTo(90));
        Assert.That(ship.Deadline(purge.AbilityId, 10), Is.EqualTo(600));
        Assert.That(runtime.ActivateEntry(purge, self, 599, 10, null, 0), Is.EqualTo(AbilityActivationResult.OnCooldown));
        Assert.That(ship.Energy.Current, Is.EqualTo(90));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void OverheatingRunsOnePenaltyOnExpiryOrDepletion(bool deplete)
    {
        using var runtime = new AbilityRuntime(GameplayTestData.Load());
        using var ship = Ship(1);
        var self = new AbilityActivationContext(ship, ship, 0);
        Assert.That(runtime.Cast("overheating", self, 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(runtime.Cast("overheating", self, 1), Is.Not.EqualTo(AbilityActivationResult.Accepted));
        if (deplete)
        {
            Assert.That(ship.TrySpendEnergy(ship.Energy.Current), Is.True);
            ship.SetStatModifiers(new(StatContributionKind.Equipment, 42),
                [new(ShipStat.EnergyProduction, StatModifierOperation.Increased, -1)]);
        }
        else ship.Expire(300);
        Assert.That(ship.ActiveBehaviours, Has.Count.EqualTo(1));
        Assert.That(ship.ActiveBehaviours[0].DefinitionId, Is.EqualTo("overheatingCooldown"));
        Assert.That(ship.Conditions, Does.Contain("overheated"));
        ship.Expire(ship.ActiveBehaviours[0].Deadline);
        Assert.That(ship.ActiveBehaviours, Is.Empty);
    }

    [Test]
    public void MiningBonusIsCappedAfterUpgradesAndDeathCancelsHooks()
    {
        using var runtime = new AbilityRuntime(GameplayTestData.Load());
        using var ship = Ship(1);
        var self = new AbilityActivationContext(ship, ship, 0);
        runtime.Cast("miningEfficiencyBoost", self, 0);
        Assert.That(ship.MiningEfficiency(65), Is.EqualTo(85).Within(1e-9));
        Assert.That(ship.MiningEfficiency(95), Is.EqualTo(100));
        ship.Expire(600);
        Assert.That(ship.MiningEfficiency(65), Is.EqualTo(65));
        runtime.Cast("overheating", self, 600);
        ship.SetHealthCurrent(0);
        Assert.That(ship.ActiveBehaviours, Is.Empty);
        Assert.That(ship.Conditions, Does.Not.Contain("overheated"));
    }
}
