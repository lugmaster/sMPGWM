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

    [TestCase("infection", "Targets", "[]")]
    [TestCase("infection", "Targets", "['Enemy', 'Enemy']")]
    [TestCase("infection", "Targets", "['Unknown']")]
    [TestCase("infection", "AffectedTargets", "['Neutral']")]
    [TestCase("psionic_drain", "AffectedTargets", "[]")]
    [TestCase("delayedExplosion", "AffectedTargets", null)]
    [TestCase("disruptiveExplosion", "AffectedTargets", null)]
    public void InvalidDirectAndAreaCategoriesAreRejected(string id, string field, string? json)
    {
        Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "ability_definitions.yml") return;
            var row = GameplayTestData.Find((JArray)document["AbilityDefinitions"]!, id);
            if (json == null) row.Remove(field);
            else row[field] = JArray.Parse(json);
        }));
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
        Assert.That(runtime.Cast("infection", new(caster, target, 0), 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(target.MovementAvailable, Is.True);
        Assert.That(target.WeaponsAvailable, Is.False);
        Assert.That(target.ShieldProtectionAvailable, Is.False);
        Assert.That(runtime.Cast("removeInfection", new(target, target, 0), 1), Is.EqualTo(AbilityActivationResult.BlockedByCondition));
        target.SetCondition(data.Conditions.GetById("infectionImmune"), true);
        Assert.That(target.WeaponsAvailable, Is.True);
        Assert.That(target.ShieldProtectionAvailable, Is.True);
        Assert.That(runtime.Cast("removeInfection", new(target, target, 0), 2), Is.EqualTo(AbilityActivationResult.Accepted));
    }

    [TestCase(1e-50)]
    [TestCase(2e19)]
    public void TemporaryAreaRejectsRadiusThatCannotBeSimulated(double radius)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "targeting_definitions.yml") return;
            GameplayTestData.Find((JArray)document["TargetingDefinitions"]!, "area")["Radius"] = radius;
        }));
        Assert.That(error!.Message, Does.Contain("psionic_drain").And.Contain("area").And.Contain("Radius"));
    }

    [TestCase("AddFlat")]
    [TestCase("AddBaselineFraction")]
    public void OverflowingDefinitionModifierSumsFailLoading(string operation)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "behaviour_definitions.yml") return;
            var behaviour = GameplayTestData.Find((JArray)document["BehaviourDefinitions"]!, "shieldCapacityBoost");
            var modifier = new JObject
            {
                ["StatId"] = "shield", ["ValueKind"] = "Maximum", ["Operation"] = operation, ["Value"] = double.MaxValue
            };
            behaviour["Modifiers"] = new JArray(modifier, modifier.DeepClone());
        }));
        Assert.That(error!.Message, Does.Contain("behaviour_definitions.yml").And.Contain("shieldCapacityBoost")
            .And.Contain("Modifiers").And.Contain("sum overflows"));
    }

    [Test]
    public void DifferentModifierOperationsHaveIndependentSums()
    {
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
