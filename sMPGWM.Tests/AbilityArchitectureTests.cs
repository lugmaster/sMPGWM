using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests;

public sealed class AbilityArchitectureTests
{
    [Test]
    public void DefinitionsAreTypedValidatedAndImmutable()
    {
        JObject? original = null;
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "ability_definitions.yml") original = document;
        });
        var ability = data.AbilityDefinitions.GetById("shieldCapacityBoost");
        Assert.That(data.Effects.GetById(ability.EffectId), Is.TypeOf<ApplyBehaviourEffect>());
        Assert.That(data.Effects.GetById("infectionProjectile"), Is.TypeOf<LaunchProjectileEffect>());
        Assert.That(data.Effects.GetById("removeDisrupted"), Is.TypeOf<SequenceEffect>());
        Assert.That(data.Behaviours.GetById("overheating").OnRemove!.EffectId, Is.EqualTo("overheatingCooldown"));
        Assert.That(data.Behaviours.GetById("maxHealthRot").PeriodicAccumulator!.IntervalMs, Is.EqualTo(1000));
        Assert.That(data.Projectiles.GetById("empBall").Speed, Is.EqualTo(800));
        Assert.That(data.DamageSources.GetById("physical").Id, Is.EqualTo("physical"));
        Assert.That(data.Conditions.GetById("dead").Id, Is.EqualTo("dead"));
        Assert.That(data.Classifications.GetById("infection").Id, Is.EqualTo("infection"));
        Assert.That(data.Stats.GetById("shield").IsResource, Is.True);
        Assert.That(data.Stats.GetById("speed").IsResource, Is.False);
        Assert.That(data.AbilityDefinitions.TryGetById("missing", out _), Is.False);
        GameplayTestData.Find((JArray)original!["AbilityDefinitions"]!, ability.Id)["DisplayName"] = "changed";
        Assert.That(ability.DisplayName, Is.EqualTo("Shield Capacity Boost"));
        Assert.Throws<NotSupportedException>(() => ((IList<string>)ability.BlockedByConditions).Add("dead"));

        var categories = ItemTestData.ParseCategories(GameplayTestData.Read("items/item_category_definitions.yml", "items/item_category_schema.yml"), _ => null!);
        var itemDocument = GameplayTestData.ReadItems();
        GameplayTestData.Find((JArray)itemDocument["Items"]!, "graphite_raw")["BehaviourGrants"] = new JArray(new JObject
        {
            ["BehaviourId"] = "infection", ["While"] = "Carried", ["Lifetime"] = "WhileSourceActive"
        });
        var items = ItemTestData.ParseItems(itemDocument, categories, _ => null!);
        var all = new List<ItemDefinition>(items.Values);
        GameplayCatalogueValidator.ValidateItems(data, all);
        Assert.That(items["graphite_raw"].BehaviourGrants[0], Is.EqualTo(new ItemBehaviourGrant("infection", BehaviourGrantWhile.Carried, BehaviourGrantLifetime.WhileSourceActive)));
        var invalidItem = new ResourceItemDefinition("invalid", "Invalid", "Resource", "", false, 1, null!)
        { BaseValue = 20,
            CategoryId = "resource", Mass = 1,
            BehaviourGrants = new[] { new ItemBehaviourGrant("missing", BehaviourGrantWhile.Carried, BehaviourGrantLifetime.WhileSourceActive) }
        };
        Assert.Catch<ArgumentException>(() => GameplayCatalogueValidator.ValidateItems(data, new[] { invalidItem }));

        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "ability_definitions.yml")
                GameplayTestData.Find((JArray)document["AbilityDefinitions"]!, "shieldCapacityBoost")["EffectId"] = "missingEffect";
        }));
        Assert.That(error!.Message, Does.Contain("ability_definitions.yml").And.Contain("shieldCapacityBoost").And.Contain("EffectId").And.Contain("missingEffect"));
        Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "effect_definitions.yml") ((JArray)document["EffectDefinitions"]!).Add(document["EffectDefinitions"]![0]!.DeepClone());
        }));
        Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "behaviour_definitions.yml")
                GameplayTestData.Find((JArray)document["BehaviourDefinitions"]!, "infection")["OnExpireEffectId"] = "infection";
        }));
        Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "behaviour_definitions.yml")
                GameplayTestData.Find((JArray)document["BehaviourDefinitions"]!, "infection")["Modifiers"]![0]!["ValueKind"] = "Maximum";
        }));
        Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "ability_definitions.yml") document["AbilityDefinitions"]![0]!["UnknownField"] = true;
        }));
        Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "effect_definitions.yml")
                GameplayTestData.Find((JArray)document["EffectDefinitions"]!, "shieldCapacityBoost")["Kind"] = "DealDamage";
        }));
        Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "effect_definitions.yml")
                GameplayTestData.Find((JArray)document["EffectDefinitions"]!, "disruptionArea")["TargetingId"] = "self";
        }));
    }

    [Test]
    public void AbilitiesExecuteByDefinitionWithIndependentLifetime()
    {
        var data = GameplayTestData.Load(variants: true);
        using var runtime = new AbilityRuntime(data);
        var state = ShipRuntimeFixture.WithShield(100, 40);
        state.AbilityGrants.SetSource("skill", new[] { "shieldCapacityBoost", "shieldAlias" });
        state.AbilityGrants.SetSource("item:1", new[] { "shieldVariant" });
        var context = new AbilityActivationContext(state, state, 0);
        Assert.That(runtime.Activate("shieldCapacityBoost", context, 100), Is.EqualTo(AbilityActivationResult.Accepted));
        var first = state.ActiveBehaviours[0];
        Assert.That(runtime.Activate("shieldVariant", context, 200), Is.EqualTo(AbilityActivationResult.Accepted));
        var second = state.ActiveBehaviours[1];
        Assert.That(state.Shield.Capacity, Is.EqualTo(175));
        Assert.That(state.Shield.Current, Is.EqualTo(40));
        Assert.That(first.RuntimeId, Is.Not.EqualTo(second.RuntimeId));
        Assert.That(runtime.Activate("shieldAlias", context, 300), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(state.ActiveBehaviours.Count, Is.EqualTo(2));
        Assert.That(state.ActiveBehaviours[0].RuntimeId, Is.EqualTo(first.RuntimeId));
        Assert.That(state.ActiveBehaviours[0].Deadline, Is.EqualTo(2100));
        Assert.That(state.ActiveBehaviours[1], Is.EqualTo(second));
        state.AbilityGrants.RemoveSource("item:1");
        Assert.That(runtime.Activate("shieldVariant", context, 400), Is.EqualTo(AbilityActivationResult.AbilityNotGranted));
        Assert.That(state.ActiveBehaviours[1], Is.EqualTo(second));
        Assert.That(state.Expire(799), Is.False);
        Assert.That(state.Expire(800), Is.True);
        Assert.That(state.Shield.Capacity, Is.EqualTo(150));
        Assert.That(state.Expire(2099), Is.False);
        Assert.That(state.Expire(2100), Is.True);
        Assert.That(state.Shield.Capacity, Is.EqualTo(100));
        Assert.That(runtime.Activate("shieldCapacityBoost", context, 2100), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(state.ActiveBehaviours[0].RuntimeId, Is.Not.EqualTo(first.RuntimeId));
        Assert.That(state.ActiveBehaviours[0].Deadline, Is.EqualTo(3900));

        var ally = ShipRuntimeFixture.WithShield(100, 40);
        state.SetFaction(1);
        ally.SetFaction(1);
        Assert.That(runtime.Activate("shieldCapacityBoost", context with { Target = ally, DistanceSquared = 360000 }, 2200), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ally.ActiveBehaviours[0].Deadline, Is.EqualTo(4000));
        Assert.That(state.ActiveBehaviours[0].Deadline, Is.EqualTo(3900));
        Assert.That(data.Behaviours.GetById("shieldCapacityBoost").Lifetime.DurationMs, Is.EqualTo(30000));
        state.AbilityGrants.SetSource("secondSkill", new[] { "shieldCapacityBoost" });
        state.AbilityGrants.RemoveSource("skill");
        Assert.That(runtime.Activate("shieldCapacityBoost", context, 2300), Is.EqualTo(AbilityActivationResult.Accepted));
        state.AbilityGrants.RemoveSource("secondSkill");
        Assert.That(runtime.Activate("shieldCapacityBoost", context, 2400), Is.EqualTo(AbilityActivationResult.AbilityNotGranted));
        runtime.Dispose();
        Assert.That(runtime.Activate("shieldCapacityBoost", context, 2500), Is.EqualTo(AbilityActivationResult.SessionEnded));
        using var nextSession = new AbilityRuntime(data);
        var nextState = ShipRuntimeFixture.WithShield(100, 40);
        Assert.That(nextSession.Activate("shieldCapacityBoost", new(nextState, nextState, 0), 0), Is.EqualTo(AbilityActivationResult.AbilityNotGranted));
    }

    [Test]
    public void UnsupportedAndUnauthorizedActivationsCannotMutateState()
    {
        using var runtime = new AbilityRuntime(GameplayTestData.Load());
        var state = ShipRuntimeFixture.WithShield(100, 40);
        var revision = state.Revision;
        var context = new AbilityActivationContext(state, state, 0);
        Assert.That(runtime.Activate("shieldCapacityBoost", context, 0), Is.EqualTo(AbilityActivationResult.AbilityNotGranted));
        Assert.That(runtime.GameplayCatalogues.AbilityDefinitions.IsSupported("delayedExplosion", out var reason), Is.False);
        Assert.That(reason, Does.Contain("delayedExplosion"));
        state.AbilityGrants.SetSource("fixture", new[] { "shieldCapacityBoost", "delayedExplosion" });
        Assert.That(runtime.Activate("delayedExplosion", context, 0), Is.EqualTo(AbilityActivationResult.UnsupportedAbility));
        var silenced = ShipRuntimeFixture.WithShield(100, 40);
        silenced.AbilityGrants.SetSource("fixture", new[] { "shieldCapacityBoost" });
        silenced.SetCondition(runtime.GameplayCatalogues.Conditions.GetById("silenced"), true);
        Assert.That(runtime.Activate("shieldCapacityBoost", context with { Caster = silenced }, 0), Is.EqualTo(AbilityActivationResult.BlockedByCondition));
        Assert.That(runtime.Activate("shieldCapacityBoost", context with { Target = ShipRuntimeFixture.WithShield(100, 40) }, 0), Is.EqualTo(AbilityActivationResult.TargetIsNotALivingAlly));
        Assert.That(runtime.Activate("shieldCapacityBoost", context with { DistanceSquared = 360001 }, 0), Is.EqualTo(AbilityActivationResult.OutOfRange));
        Assert.That(state.Revision, Is.EqualTo(revision));
        Assert.That(state.ActiveBehaviours, Is.Empty);
        foreach (var field in new[] { "Costs", "TargetingId" })
        {
            using var unsupported = new AbilityRuntime(GameplayTestData.Load(edit: (file, document) =>
            {
                if (field == "TargetingId" && file == "enemies.yml") document["Enemies"]![0]!["AbilityIds"] = new JArray();
                if (file != "ability_definitions.yml") return;
                var ability = GameplayTestData.Find((JArray)document["AbilityDefinitions"]!, "shieldCapacityBoost");
                if (field == "Costs") ability[field] = new JArray(new JObject { ["StatId"] = "energy_storage", ["Amount"] = 1 });
                else ability[field] = "hostileMechanical";
            }));
            Assert.That(unsupported.GameplayCatalogues.AbilityDefinitions.IsSupported("shieldCapacityBoost", out _), Is.False, field);
            Assert.That(unsupported.Activate("shieldCapacityBoost", context, 1), Is.EqualTo(AbilityActivationResult.UnsupportedAbility));
        }
        Assert.That(state.Shield.Capacity, Is.EqualTo(100));
    }
}


