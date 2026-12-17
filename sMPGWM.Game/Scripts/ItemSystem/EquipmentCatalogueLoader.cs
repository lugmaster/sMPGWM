using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.ItemSystem;

internal static class EquipmentCatalogueLoader
{
    internal static readonly CatalogueSource ModifierSource = new("modifier_definitions.yml", "modifier_definitions.schema.yml", "ModifierDefinitions");
    internal static readonly CatalogueSource CategorySource = new("equipment_category_definitions.yml", "equipment_category_definitions.schema.yml",
        "EquipmentCategoryDefinitions", UserDirectory: "items/", DefaultDirectory: "items/");
    internal static readonly CatalogueSource TierSource = new("equipment_tier_definitions.yml", "equipment_tier_definitions.schema.yml",
        "EquipmentTierDefinitions", IdentityField: "Tier") { IntegerIdentity = true };
    internal static readonly CatalogueSource ShardQualitySource = new("shard_quality_definitions.yml", "shard_quality_definitions.schema.yml", "ShardQualityDefinitions");
    internal static readonly CatalogueSource StardustQualitySource = new("stardust_quality_definitions.yml", "stardust_quality_definitions.schema.yml", "StardustQualityDefinitions");

    internal static DefinitionSet<EquipmentModifierDefinition> LoadModifiers(Func<CatalogueSource, JObject> read) =>
        new(CatalogueParser.Load(new Catalogue<EquipmentModifierDefinition>(ModifierSource, Modifier), read), ModifierSource);

    internal static DefinitionSet<EquipmentCategoryDefinition> LoadCategories(Func<CatalogueSource, JObject> read) =>
        new(CatalogueParser.Load(new Catalogue<EquipmentCategoryDefinition>(CategorySource, row =>
            new(Text(row, "Id"), Text(row, "DisplayName"), Strings(row, "AdditionalModifierIds"))), read), CategorySource);

    internal static EquipmentTierDefinitions LoadTiers(Func<CatalogueSource, JObject> read) => new(
        CatalogueParser.Load(new Catalogue<EquipmentTierDefinition>(TierSource, row =>
            new(Integer(row, "Tier", 1, 5), Integer(row, "ShardSlots", 0), Integer(row, "StardustSlots", 0))), read));

    internal static DefinitionSet<IngredientQualityDefinition> LoadQualities(CatalogueSource source, Func<CatalogueSource, JObject> read) =>
        new(CatalogueParser.Load(new Catalogue<IngredientQualityDefinition>(source, Quality), read), source);

    private static EquipmentModifierDefinition Modifier(JToken row)
    {
        var operation = Text(row, "Operation") switch
        {
            "Flat" => EquipmentModifierOperation.Flat,
            "Increased" => EquipmentModifierOperation.Increased,
            _ => throw new ArgumentException("Operation: expected Flat or Increased.")
        };
        if (row["TierValues"] is not JArray { Count: > 0 } values)
            throw new ArgumentException("TierValues: expected a nonempty array.");
        var tiers = new double[values.Count];
        for (var i = 0; i < tiers.Length; i++)
        {
            if (values[i].Type is not (JTokenType.Integer or JTokenType.Float))
                throw new ArgumentException($"TierValues[{i}]: expected a finite number.");
            tiers[i] = (double)values[i];
            if (!double.IsFinite(tiers[i])) throw new ArgumentException($"TierValues[{i}]: expected a finite number.");
        }
        return new(Text(row, "Id"), Text(row, "DisplayName"), Text(row, "Description"), Text(row, "StatId"), operation,
            Array.AsReadOnly(tiers));
    }

    private static IngredientQualityDefinition Quality(JToken row)
    {
        if (row["ModifierSlots"] is not JArray { Count: > 0 } slots)
            throw new ArgumentException("ModifierSlots: expected a nonempty array.");
        var result = new ModifierSlotDefinition[slots.Count];
        var tiers = new HashSet<int>();
        var total = 0;
        for (var i = 0; i < result.Length; i++)
        {
            var tier = Integer(slots[i], "Tier", 1);
            var count = Integer(slots[i], "Slots", 1);
            if (!tiers.Add(tier)) throw new ArgumentException($"ModifierSlots: duplicate Tier '{tier}'.");
            total = checked(total + count);
            result[i] = new(tier, count);
        }
        return new(Text(row, "Id"), Text(row, "DisplayName"), Text(row, "Description"), Array.AsReadOnly(result));
    }

    internal static IReadOnlyList<string> Strings(JToken row, string field)
    {
        if (row[field] is not JArray values) throw new ArgumentException($"{field}: expected an array.");
        var result = new string[values.Count];
        var unique = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < result.Length; i++)
        {
            if (values[i].Type != JTokenType.String || string.IsNullOrWhiteSpace((string?)values[i]))
                throw new ArgumentException($"{field}[{i}]: expected a nonempty identifier.");
            result[i] = (string)values[i]!;
            if (!unique.Add(result[i])) throw new ArgumentException($"{field}: duplicate reference '{result[i]}'.");
        }
        return Array.AsReadOnly(result);
    }

    private static string Text(JToken row, string field) => row[field]?.Type == JTokenType.String &&
        !string.IsNullOrWhiteSpace((string?)row[field]) ? (string)row[field]! :
        throw new ArgumentException($"{field}: expected a nonempty string.");

    private static int Integer(JToken row, string field, int minimum, int maximum = int.MaxValue)
    {
        if (row[field]?.Type != JTokenType.Integer || (long)row[field]! < minimum || (long)row[field]! > maximum)
            throw new ArgumentException($"{field}: expected an integer between {minimum} and {maximum}.");
        return (int)row[field]!;
    }

    internal static void Validate(GameplayCatalogues data)
    {
        CatalogueParser.WithSource(ModifierSource, () =>
        {
            foreach (var modifier in data.Modifiers.All)
            {
                if (!data.Stats.TryGetById(modifier.StatId, out _))
                    throw new ArgumentException($"Modifier '{modifier.Id}' references unknown StatId '{modifier.StatId}'.");
                if (modifier.StatId is "armor_penetration" or "shield_damage" && modifier.Operation != EquipmentModifierOperation.Flat)
                    throw new ArgumentException($"Modifier '{modifier.Id}' must use Flat for {modifier.StatId}.");
                if (modifier.StatId == "projectile_mobility" && modifier.Operation != EquipmentModifierOperation.Increased)
                    throw new ArgumentException($"Modifier '{modifier.Id}' must use Increased for {modifier.StatId}.");
            }
            return true;
        });
        CatalogueParser.WithSource(CategorySource, () =>
        {
            foreach (var category in data.EquipmentCategories.All)
                foreach (var id in category.AdditionalModifierIds)
                    if (!data.Modifiers.TryGetById(id, out _))
                        throw new ArgumentException($"Equipment category '{category.Id}' references unknown AdditionalModifierIds '{id}'.");
            return true;
        });
        CatalogueParser.WithSource(ItemCatalogueLoader.CategorySource, () =>
        {
            foreach (var category in data.ItemCategories.All)
            {
                if ((category.Id is "drone" or "kit") != (category.TabCategoryId == "consumable") ||
                    category.Id == "psionic_runtime" && category.TabCategoryId != "modules")
                    throw new ArgumentException($"Category '{category.Id}' has incompatible TabCategoryId '{category.TabCategoryId}'.");
                if (ItemDefinitionParser.IsEquipmentCategory(category.Id) != (category.EquipmentCategoryId != null))
                    throw new ArgumentException($"Category '{category.Id}' must declare EquipmentCategoryId exactly when it is equipment.");
                if (category.EquipmentCategoryId is { } id && !data.EquipmentCategories.TryGetById(id, out _))
                    throw new ArgumentException($"Category '{category.Id}' references unknown EquipmentCategoryId '{id}'.");
            }
            return true;
        });
        foreach (var item in data.Items.All)
        {
            CatalogueParser.WithSource(data.Items.SourceFor(item.Id)!, () =>
            {
                if (item.Tier is { } tier && !data.EquipmentTiers.TryGetByTier(tier, out _))
                    throw new ArgumentException($"Item '{item.Id}' references unknown Tier '{tier}'.");
                foreach (var entry in item.Abilities)
                    if (!data.AbilityDefinitions.IsSupported(entry.AbilityId, out var reason))
                        throw new ArgumentException($"Item '{item.Id}', Abilities '{entry.AbilityId}': {reason}");
                if (item is IngredientItemDefinition ingredient)
                {
                    var operation = item is ShardItemDefinition ? EquipmentModifierOperation.Flat : EquipmentModifierOperation.Increased;
                    foreach (var id in ingredient.OfferedModifierIds)
                    {
                        if (!data.Modifiers.TryGetById(id, out var modifier))
                            throw new ArgumentException($"Item '{item.Id}' references unknown OfferedModifierIds '{id}'.");
                        if (modifier.Operation != operation)
                            throw new ArgumentException($"Item '{item.Id}' may only offer {operation} modifiers ('{id}').");
                    }
                }
                return true;
            });
        }
        ValidateQualityTiers(data, data.ShardQualities, ShardQualitySource, true);
        ValidateQualityTiers(data, data.StardustQualities, StardustQualitySource, false);
    }

    private static void ValidateQualityTiers(GameplayCatalogues data, DefinitionSet<IngredientQualityDefinition> qualities,
        CatalogueSource source, bool shards)
    {
        CatalogueParser.WithSource(source, () =>
        {
            var highestTier = 0;
            var qualityId = "";
            foreach (var quality in qualities.All)
                foreach (var slot in quality.ModifierSlots)
                {
                    if (slot.Tier <= highestTier) continue;
                    highestTier = slot.Tier;
                    qualityId = quality.Id;
                }

            foreach (var item in data.Items.All)
            {
                if (item is not IngredientItemDefinition ingredient || (item is ShardItemDefinition) != shards) continue;
                foreach (var id in ingredient.OfferedModifierIds)
                    if (highestTier > data.Modifiers.GetById(id).TierValues.Count)
                        throw new ArgumentException($"Quality '{qualityId}' Tier {highestTier} exceeds TierValues for modifier '{id}'.");
            }
            return true;
        });
    }
}
