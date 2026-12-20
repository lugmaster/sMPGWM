using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests;

public sealed class AbilityPreparationTests
{
    [Test]
    public void ModdedShipCategoriesApplyIndependentlyToAbilitiesSharingAProfile()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "ability_definitions.yml") return;
            GameplayTestData.Find((JArray)document["AbilityDefinitions"]!, "infection")["Targets"] = new JArray("Allied", "Neutral");
        });
        using var runtime = new AbilityRuntime(data);
        using var caster = ShipRuntimeFixture.WithCombatSystems();
        using var target = ShipRuntimeFixture.WithCombatSystems();
        caster.SetFaction(1);
        target.SetFaction(2);
        var cast = new AbilityActivationContext(caster, target, 0);
        Assert.That(runtime.Cast("infection", cast, 0), Is.EqualTo(AbilityActivationResult.InvalidTarget));
        Assert.That(runtime.Cast("infection", cast with { Target = caster }, 0), Is.EqualTo(AbilityActivationResult.InvalidTarget));
        target.SetFaction(0);
        Assert.That(runtime.Cast("energyProductionPenalty", cast, 0), Is.EqualTo(AbilityActivationResult.TargetIsNotALivingHostile));
        Assert.That(runtime.Cast("infection", cast, 0), Is.EqualTo(AbilityActivationResult.Accepted));
        target.SetFaction(1);
        Assert.That(runtime.Cast("infection", cast, 1), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(target.ActiveBehaviours, Has.Count.EqualTo(2));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PurgeAcceptsSelfAlliesAndNeutralsAndRequiresExplicitEnemyTargeting(bool enableEnemy)
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (!enableEnemy || file != "ability_definitions.yml") return;
            var purge = GameplayTestData.Find((JArray)document["AbilityDefinitions"]!, "purge");
            ((JArray)purge["Targets"]!).Add("Enemy");
        });
        using var runtime = new AbilityRuntime(data);
        using var caster = ShipRuntimeFixture.WithCombatSystems();
        using var target = ShipRuntimeFixture.WithCombatSystems();
        caster.SetFaction(1);
        var cast = new AbilityActivationContext(caster, target, 0);
        Assert.That(runtime.Cast("purge", cast with { Target = caster }, 0), Is.EqualTo(AbilityActivationResult.Accepted));
        target.SetFaction(1);
        Assert.That(runtime.Cast("purge", cast, 1), Is.EqualTo(AbilityActivationResult.Accepted));
        target.SetFaction(0);
        Assert.That(runtime.Cast("purge", cast, 2), Is.EqualTo(AbilityActivationResult.Accepted));
        target.SetFaction(2);
        Assert.That(runtime.CastRuntime("psionic_runtime_infection", cast, 3), Is.EqualTo(AbilityActivationResult.Accepted));
        var expected = enableEnemy ? AbilityActivationResult.Accepted : AbilityActivationResult.InvalidTarget;
        Assert.That(runtime.Cast("purge", cast, 4), Is.EqualTo(expected));
        Assert.That(target.ActiveBehaviours, Has.Count.EqualTo(enableEnemy ? 0 : 1));
    }

    [Test]
    public void AbilityTargetsMustMatchTheDirectOrAreaEffect()
    {
        Reject("infection", "Targets", new JArray("Enemy", "Enemy"));
        Reject("infection", "Targets", new JArray("Unknown"));
        Reject("infection", "AffectedTargets", new JArray("Neutral"));
        Reject("psionic_drain", "AffectedTargets", new JArray());
        Reject("disruptiveExplosion", "Targets", new JArray("Enemy"));
        Reject("disruptiveExplosion", "AffectedTargets", new JArray());
        Reject("delayedExplosion", "AffectedTargets", null);

        static void Reject(string id, string field, JArray? targets)
        {
            Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
            {
                if (file != "ability_definitions.yml") return;
                var row = GameplayTestData.Find((JArray)document["AbilityDefinitions"]!, id);
                if (targets == null) row.Remove(field);
                else row[field] = targets;
            }), $"{id}.{field} = {targets}");
        }
    }

    [Test]
    public void DisruptiveExplosionSelectsAPointAndAffectsOnlyHostileMechanicalShips()
    {
        var data = GameplayTestData.Load();
        Assert.That(data.AbilityDefinitions.TryGetPlan("disruptiveExplosion", out var plan), Is.True);
        Assert.That(plan.Definition.Targets, Is.EqualTo(TargetCategories.None));
        Assert.That(plan.Definition.AffectedTargets, Is.EqualTo(TargetCategories.Enemy));
        Assert.That(plan.Targeting.Kind, Is.EqualTo(TargetKind.Point));
        Assert.That(plan.Targeting.MaxRange, Is.EqualTo(600));
        var orb = (DeployOrbEffect)plan.Effect;
        var blast = data.Targeting.GetById(orb.TargetingId);
        Assert.That(blast.Kind, Is.EqualTo(TargetKind.Area));
        Assert.That(blast.MechanicalOnly, Is.True);
        Assert.That(blast.Radius, Is.EqualTo(200));
        Assert.That(orb.BehaviourId, Is.EqualTo("disrupted"));
        Assert.That(orb.DurationMs, Is.EqualTo(5000));
        Assert.That(orb.Speed, Is.EqualTo(800));
    }

    [TestCase("BehaviourId", "energyStorageMalfunction")]
    [TestCase("TargetingId", "mechanical")]
    [TestCase("Speed", 0)]
    [TestCase("Speed", 1e-50)]
    [TestCase("Speed", 2e19)]
    [TestCase("DurationMs", 0)]
    [TestCase("DurationMs", 3600001)]
    public void OrbRequiresTimedBehaviourAreaAndValidTravel(string field, object value)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "effect_definitions.yml") return;
            GameplayTestData.Find((JArray)document["EffectDefinitions"]!, "disruptiveExplosion")[field] = new JValue(value);
        }));
        Assert.That(error!.Message, Does.Contain("effect_definitions.yml"));
    }

    [Test]
    public void BehaviourExpiryCannotDeployAnOrb()
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "behaviour_definitions.yml")
                GameplayTestData.Find((JArray)document["BehaviourDefinitions"]!, "infection")["OnExpireEffectId"] = "disruptiveExplosion";
        }));
        Assert.That(error!.Message, Does.Contain("disruptiveExplosion").And.Contain("direct cast"));
    }

    [Test]
    public void ModdedCapabilitiesCanDisableIndividualSystemsWithoutDisruption()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "behaviour_definitions.yml") return;
            var behaviour = GameplayTestData.Find((JArray)document["BehaviourDefinitions"]!, "infection");
            behaviour["DisabledCapabilities"] = new JArray("Weapons", "Shields", "Abilities");
        });
        using var runtime = new AbilityRuntime(data);
        using var caster = ShipRuntimeFixture.WithCombatSystems();
        using var target = ShipRuntimeFixture.WithCombatSystems();
        target.SetFaction(1);
        caster.SetFaction(2);
        Assert.That(runtime.CastRuntime("psionic_runtime_infection", new(caster, target, 0), 0),
            Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(target.MovementAvailable, Is.True);
        Assert.That(target.WeaponsAvailable, Is.False);
        Assert.That(target.ShieldProtectionAvailable, Is.False);
        Assert.That(runtime.Cast("purge", new(target, target, 0), 1), Is.EqualTo(AbilityActivationResult.BlockedByCondition));
        target.SetCondition(data.Conditions.GetById("infectionImmune"), true);
        Assert.That(target.WeaponsAvailable, Is.True);
        Assert.That(target.ShieldProtectionAvailable, Is.True);
        Assert.That(runtime.Cast("purge", new(target, target, 0), 2), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(target.ActiveBehaviours, Is.Empty);
    }

    [TestCase("area", "psionic_drain", 1e-50)]
    [TestCase("area", "psionic_drain", 2e19)]
    [TestCase("mechanicalArea", "disruptiveExplosion", 1e-25)]
    [TestCase("mechanicalArea", "disruptiveExplosion", 2e19)]
    public void AreaRejectsRadiusThatCannotBeSimulated(string profile, string ability, double radius)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "targeting_definitions.yml") return;
            GameplayTestData.Find((JArray)document["TargetingDefinitions"]!, profile)["Radius"] = radius;
        }));
        Assert.That(error!.Message, Does.Contain(ability).And.Contain(profile).And.Contain("Radius"));
    }

    [Test]
    public void OnlyModifiersWithTheSameOperationCanOverflowTheirSum()
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "behaviour_definitions.yml") return;
            var behaviour = GameplayTestData.Find((JArray)document["BehaviourDefinitions"]!, "shieldCapacityBoost");
            var modifier = new JObject
            {
                ["StatId"] = "shield", ["ValueKind"] = "Maximum", ["Operation"] = "AddFlat", ["Value"] = double.MaxValue
            };
            behaviour["Modifiers"] = new JArray(modifier, modifier.DeepClone());
        }));
        Assert.That(error!.Message, Does.Contain("behaviour_definitions.yml").And.Contain("shieldCapacityBoost")
            .And.Contain("Modifiers").And.Contain("sum overflows"));

        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "behaviour_definitions.yml") return;
            var behaviour = GameplayTestData.Find((JArray)document["BehaviourDefinitions"]!, "shieldCapacityBoost");
            behaviour["Modifiers"] = new JArray(
                new JObject { ["StatId"] = "shield", ["ValueKind"] = "Maximum", ["Operation"] = "AddFlat", ["Value"] = double.MaxValue },
                new JObject { ["StatId"] = "shield", ["ValueKind"] = "Maximum", ["Operation"] = "AddBaselineFraction", ["Value"] = double.MaxValue });
        });
        Assert.That(data.AbilityDefinitions.TryGetPlan("shieldCapacityBoost", out var plan), Is.True);
        Assert.That(plan.Behaviour, Is.Not.Null);
        Assert.That(plan.Behaviour!.Modifiers, Is.EquivalentTo(new[]
        {
            new StatModifier(ShipStat.ShieldCapacity, StatModifierOperation.Flat, double.MaxValue),
            new StatModifier(ShipStat.ShieldCapacity, StatModifierOperation.Increased, double.MaxValue)
        }));
    }

    [Test]
    public void AllBundledAbilitiesAreExecutable()
    {
        var data = GameplayTestData.Load();
        Assert.That(data.SupportDiagnostics, Is.Empty);
        foreach (var ability in data.AbilityDefinitions.All)
        {
            Assert.That(data.AbilityDefinitions.TryGetPlan(ability.Id, out var plan), Is.True, ability.Id);
            Assert.That(plan.Effect, Is.SameAs(data.Effects.GetById(ability.EffectId)), ability.Id);
        }
    }

    [Test]
    public void CataloguesOwnPlansAndSessionsRemainIndependent()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "enemies.yml")
                document["Enemies"]![0]!["Abilities"] = new JArray(new JObject
                {
                    ["AbilityId"] = "shieldCapacityBoost", ["CooldownMs"] = 3000, ["Costs"] = new JArray()
                });
        });
        Assert.That(data.AbilityDefinitions.TryGetPlan("shieldCapacityBoost", out var plan), Is.True);
        using var first = new AbilityRuntime(data);
        using var second = new AbilityRuntime(data);
        Assert.That(first.GameplayCatalogues.AbilityDefinitions.TryGetPlan("shieldCapacityBoost", out var firstPlan), Is.True);
        Assert.That(second.GameplayCatalogues.AbilityDefinitions.TryGetPlan("shieldCapacityBoost", out var secondPlan), Is.True);
        Assert.That(firstPlan, Is.SameAs(plan));
        Assert.That(secondPlan, Is.SameAs(plan));
        var separate = GameplayTestData.Load();
        Assert.That(separate.AbilityDefinitions.TryGetPlan("shieldCapacityBoost", out var separatePlan), Is.True);
        Assert.That(separatePlan, Is.Not.SameAs(plan));
        using var state = new ShipRuntime(data.Ships.GetById("alien_fighter"));
        state.InitializeResources();
        var context = new AbilityActivationContext(state, state, 0);
        Assert.That(first.Activate("shieldCapacityBoost", context, 100), Is.EqualTo(AbilityActivationResult.Accepted));
        var firstId = state.ActiveBehaviours[0].RuntimeId;
        first.Dispose();
        Assert.That(first.Activate("shieldCapacityBoost", context, 100), Is.EqualTo(AbilityActivationResult.SessionEnded));
        using var otherState = new ShipRuntime(data.Ships.GetById("alien_fighter"));
        otherState.InitializeResources();
        var otherContext = new AbilityActivationContext(otherState, otherState, 0);
        Assert.That(second.Activate("shieldCapacityBoost", otherContext, 200), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(otherState.ActiveBehaviours[0].RuntimeId, Is.EqualTo(firstId));
        Assert.That(data.AbilityDefinitions.TryGetPlan("shieldCapacityBoost", out var retained), Is.True);
        Assert.That(retained, Is.SameAs(plan));
    }
}
