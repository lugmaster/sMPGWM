using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AbilitySystem;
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
        Assert.That(data.Effects.GetById("disruptiveExplosion"), Is.TypeOf<DeployOrbEffect>());
        Assert.That(data.Effects.GetById("purge"), Is.TypeOf<RemoveBehavioursEffect>());
        Assert.That(data.Behaviours.GetById("overheating").OnRemove!.EffectId, Is.EqualTo("overheatingCooldown"));
        Assert.That(data.Behaviours.GetById("infection").PeriodicAccumulator!.IntervalMs, Is.EqualTo(1000));
        Assert.That(data.Projectiles.GetById("heavy_canon_standard").Flight.Speed, Is.EqualTo(800));
        var explosion = (DealDamageEffect)data.Effects.GetById("physicalExplosionDamage");
        Assert.That(explosion.DamageSource, Is.SameAs(data.DamageSources.GetById("explosive")));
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
        GameplayTestData.Find((JArray)itemDocument["Items"]!, "graphite_regolith")["BehaviourGrants"] = new JArray(new JObject
        {
            ["BehaviourId"] = "infection", ["While"] = "Carried", ["Lifetime"] = "WhileSourceActive"
        });
        var items = ItemTestData.ParseItems(itemDocument, categories, _ => null!);
        var all = new List<ItemDefinition>(items.Values);
        GameplayCatalogueValidator.ValidateItems(data, all);
        Assert.That(items["graphite_regolith"].BehaviourGrants[0], Is.EqualTo(new ItemBehaviourGrant("infection", BehaviourGrantWhile.Carried, BehaviourGrantLifetime.WhileSourceActive)));
        var invalidItem = new ResourceItemDefinition("invalid", "Invalid", "Resource", "", false, 1, null!)
        { BaseValue = 20,
            CategoryId = "resource", ItemKind = "resource", Mass = 1,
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
                GameplayTestData.Find((JArray)document["EffectDefinitions"]!, "detonate")["TargetingId"] = "self";
        }));
    }

    [Test]
    public void AbilitiesExecuteByDefinitionWithIndependentLifetime()
    {
        var data = GameplayTestData.Load(variants: true);
        using var runtime = new AbilityRuntime(data);
        var state = ShipRuntimeFixture.WithShield(100, 40);
        AbilityActivationResult Cast(string skill, AbilityActivationContext target, long tick) =>
            runtime.ActivateEntry(new(skill, 0, []), target, tick, 1, null, 0);
        var context = new AbilityActivationContext(state, state, 0);
        Assert.That(Cast("shieldCapacityBoost", context, 100), Is.EqualTo(AbilityActivationResult.Accepted));
        var first = state.ActiveBehaviours[0];
        Assert.That(Cast("shieldVariant", context, 200), Is.EqualTo(AbilityActivationResult.Accepted));
        var second = state.ActiveBehaviours[1];
        Assert.That(state.Shield.Capacity, Is.EqualTo(175));
        Assert.That(state.Shield.Current, Is.EqualTo(40));
        Assert.That(first.RuntimeId, Is.Not.EqualTo(second.RuntimeId));
        Assert.That(Cast("shieldAlias", context, 300), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(state.ActiveBehaviours.Count, Is.EqualTo(2));
        Assert.That(state.ActiveBehaviours[0].RuntimeId, Is.EqualTo(first.RuntimeId));
        Assert.That(state.ActiveBehaviours[0].Deadline, Is.EqualTo(2100));
        Assert.That(state.ActiveBehaviours[1], Is.EqualTo(second));
        Assert.That(runtime.Activate("shieldVariant", context, 400), Is.EqualTo(AbilityActivationResult.AbilityNotGranted));
        Assert.That(state.ActiveBehaviours[1], Is.EqualTo(second));
        Assert.That(state.Expire(799), Is.False);
        Assert.That(state.Expire(800), Is.True);
        Assert.That(state.Shield.Capacity, Is.EqualTo(150));
        Assert.That(state.Expire(2099), Is.False);
        Assert.That(state.Expire(2100), Is.True);
        Assert.That(state.Shield.Capacity, Is.EqualTo(100));
        Assert.That(Cast("shieldCapacityBoost", context, 2100), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(state.ActiveBehaviours[0].RuntimeId, Is.Not.EqualTo(first.RuntimeId));
        Assert.That(state.ActiveBehaviours[0].Deadline, Is.EqualTo(3900));

        var ally = ShipRuntimeFixture.WithShield(100, 40);
        state.SetFaction(1);
        ally.SetFaction(1);
        Assert.That(Cast("shieldCapacityBoost", context with { Target = ally, DistanceSquared = 360000 }, 2200), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ally.ActiveBehaviours[0].Deadline, Is.EqualTo(4000));
        Assert.That(state.ActiveBehaviours[0].Deadline, Is.EqualTo(3900));
        Assert.That(data.Behaviours.GetById("shieldCapacityBoost").Lifetime.DurationMs, Is.EqualTo(30000));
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
        Assert.That(runtime.GameplayCatalogues.AbilityDefinitions.IsSupported("delayedExplosion", out _), Is.True);
        Assert.That(runtime.Activate("delayedExplosion", context, 0), Is.EqualTo(AbilityActivationResult.AbilityNotGranted));
        var entry = runtime.GameplayCatalogues.Items.GetById("shield_stabilizing_drone").Abilities[0];
        var silenced = ShipRuntimeFixture.WithShield(100, 40);
        silenced.SetCondition(runtime.GameplayCatalogues.Conditions.GetById("silenced"), true);
        Assert.That(runtime.ActivateEntry(entry, context with { Caster = silenced }, 0, 1, null, 0),
            Is.EqualTo(AbilityActivationResult.BlockedByCondition));
        Assert.That(runtime.ActivateEntry(entry, context with { Target = ShipRuntimeFixture.WithShield(100, 40) }, 0, 1, null, 0),
            Is.EqualTo(AbilityActivationResult.TargetIsNotALivingAlly));
        Assert.That(runtime.ActivateEntry(entry, context with { DistanceSquared = 360001 }, 0, 1, null, 0),
            Is.EqualTo(AbilityActivationResult.OutOfRange));
        Assert.That(state.Revision, Is.EqualTo(revision));
        Assert.That(state.ActiveBehaviours, Is.Empty);
        Assert.That(state.Shield.Capacity, Is.EqualTo(100));
    }

    [Test]
    public void CyclesThroughProjectileImpactAndBehaviourExpiryFailAtLoad()
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.LoadWithProjectileAbility(edit: (file, document) =>
        {
            if (file == "projectile_definitions.yml")
            {
                var projectile = GameplayTestData.Find((JArray)document["ProjectileDefinitions"]!, "shockwave");
                projectile["Abilities"]![0]!["AbilityId"] = "delayedExplosion";
            }
            if (file == "behaviour_definitions.yml")
            {
                var behaviour = GameplayTestData.Find((JArray)document["BehaviourDefinitions"]!, "delayedExplosion");
                behaviour["OnExpireEffectId"] = "launchShockwave";
            }
        }));
        Assert.That(error!.Message, Does.Contain("cycle").And.Contain("shockwave")
            .And.Contain("launchShockwave").And.Contain("delayedExplosion"));
    }

    [TestCase("salvageDrones")]
    [TestCase("psionic_drain")]
    [TestCase("disruptiveExplosion")]
    public void ImpactsCannotRequireAnotherSelection(string id)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "projectile_definitions.yml") return;
            var rocket = GameplayTestData.Find((JArray)document["ProjectileDefinitions"]!, "hazardous_rocket");
            rocket["Abilities"]![0]!["AbilityId"] = id;
        }));
        Assert.That(error!.Message, Does.Contain("projectile_definitions.yml").And.Contain("hazardous_rocket").And.Contain(id));
    }

    [Test]
    public void IncompatibleTargetingFailsBeforeAssignment()
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "ability_definitions.yml") return;
            GameplayTestData.Find((JArray)document["AbilityDefinitions"]!, "onDeathFailSafe")["TargetingId"] = "point";
        }));
        Assert.That(error!.Message, Does.Contain("ability_definitions.yml").And.Contain("onDeathFailSafe").And.Contain("point"));
    }

    [Test]
    public void ExcessiveEffectDepthFailsEvenWhenChildrenAppearFirst()
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "effect_definitions.yml") return;
            var effects = (JArray)document["EffectDefinitions"]!;
            var child = "restoreEnergy";
            for (var index = 0; index < 33; index++)
            {
                var id = "nested" + index;
                effects.Add(new JObject
                {
                    ["Id"] = id, ["DisplayName"] = id, ["Description"] = "Nested sequence",
                    ["Kind"] = "Sequence", ["EffectIds"] = new JArray(child), ["ContinueOnFailure"] = true
                });
                child = id;
            }
        }));
        Assert.That(error!.Message, Does.Contain("32 levels").And.Contain("nested"));
    }
}
