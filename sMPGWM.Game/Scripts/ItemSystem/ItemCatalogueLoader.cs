using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.ItemSystem;

internal static class ItemCatalogueLoader
{
    private const int CategoryCount = 24;

    internal static readonly CatalogueSource CategorySource =
        new("item_category_definitions.yml", "item_category_schema.yml", "Categories", UserDirectory: "items/", DefaultDirectory: "items/");
    internal static readonly CatalogueSource TabSource =
        new("tab_category_definition.yml", "tab_category.schema.yml", "Tabs", UserDirectory: "items/", DefaultDirectory: "items/");

    internal static IReadOnlyList<CatalogueSource> ItemSources { get; } = Array.AsReadOnly(new CatalogueSource[]
    {
        Source("engine"), Source("hull"), Source("shield_generator"), Source("reactor"),
        Source("light_weapon"), Source("medium_weapon"), Source("heavy_weapon"), Source("drone"), Source("kit"), Source("psionic_runtime"),
        Source("resources"), Source("materials"), Source("products"), Source("battery"), Source("hightech_slot"), Source("radar_scanner"),
        Source("tool_fixture"), Source("mining_laser"), Source("repairing_laser"), Source("turrets"),
        new("shard_definitions.yml", "shard_definitions.schema.yml", "ShardDefinitions", UserDirectory: "items/", DefaultDirectory: "items/"),
        new("stardust_definition.yml", "stardust_definition.schema.yml", "StardustDefinitions", UserDirectory: "items/", DefaultDirectory: "items/")
    });

    private static CatalogueSource Source(string category) =>
        new(category + ".yml", category + ".schema.yml", "Items", UserDirectory: "items/", DefaultDirectory: "items/");

    internal static DefinitionSet<ItemTabDefinition> LoadTabs(Func<CatalogueSource, JObject> read,
        Func<string, IconDefinition> resolveIcon)
    {
        var catalogue = new Catalogue<ItemTabDefinition>(TabSource, row => ItemDefinitionParser.ParseTab(row, resolveIcon));
        return new DefinitionSet<ItemTabDefinition>(CatalogueParser.Load(catalogue, source =>
        {
            var document = read(source);
            RequireVersion(document);
            return document;
        }), TabSource);
    }

    internal static ItemCategoryDefinitions LoadCategories(Func<CatalogueSource, JObject> read,
        Func<string, IconDefinition> resolveIcon) =>
        CatalogueParser.WithSource(CategorySource, () =>
        {
            var document = read(CategorySource);
            var categories = CatalogueParser.Parse(document, CategorySource,
                row => ItemDefinitionParser.ParseCategory(row, resolveIcon));
            if (categories.Length != CategoryCount)
                throw new ArgumentException($"Categories: expected all {CategoryCount} item categories.");
            return new ItemCategoryDefinitions(categories, ItemDefinitionParser.DropPath(document, "DefaultDropTexturePath"));
        });

    internal static bool AcceptsCategory(CatalogueSource source, string categoryId) => source.FileName switch
    {
        "hull.yml" => HullItemDefinition.IsHullCategory(categoryId),
        "resources.yml" => categoryId == "resource",
        "materials.yml" => categoryId == "material",
        "products.yml" => categoryId == "product",
        "mining_laser.yml" => categoryId == "mining_lasers",
        "repairing_laser.yml" => categoryId == "repairing_lasers",
        "turrets.yml" => categoryId == "turret",
        "shard_definitions.yml" => categoryId == "shard",
        "stardust_definition.yml" => categoryId == "stardust",
        _ => source.FileName == categoryId + ".yml"
    };

    internal static DefinitionSet<ItemDefinition> LoadItems(Func<CatalogueSource, JObject> read,
        DefinitionSet<ItemCategoryDefinition> categories, Func<string, IconDefinition> resolveIcon,
        WeaponCatalogues weapons)
    {
        var definitions = new List<ItemDefinition>();
        var sources = new Dictionary<string, CatalogueSource>(StringComparer.Ordinal);
        string? version = null;
        foreach (var source in ItemSources)
        {
            var catalogue = new Catalogue<ItemDefinition>(source,
                row => ItemDefinitionParser.ParseItem(row, categories.GetById, resolveIcon, weapons, source));
            var rows = CatalogueParser.Load(catalogue, current =>
            {
                var document = read(current);
                var currentVersion = (string?)document["Version"];
                if (version != null && !string.Equals(version, currentVersion, StringComparison.Ordinal))
                    throw new ArgumentException($"Version: item definition version mismatch; expected '{version}', got '{currentVersion}'.");
                RequireVersion(document);
                version = currentVersion;
                return document;
            });
            CatalogueParser.WithSource(source, () =>
            {
                foreach (var definition in rows)
                {
                    if (!sources.TryAdd(definition.Id, source))
                        throw new ArgumentException($"Id: duplicate definition '{definition.Id}' also declared in {sources[definition.Id].UserPath}.");
                    definitions.Add(definition);
                }
                return true;
            });
        }
        var items = new DefinitionSet<ItemDefinition>(definitions.ToArray(), "items", sources);
        return CatalogueParser.WithSource(CategorySource, () =>
        {
            var members = new HashSet<string>(StringComparer.Ordinal);
            foreach (var category in categories.All)
            foreach (var group in category.DropGroups)
            foreach (var member in group.Members)
            {
                if (!items.TryGetById(member.ItemId, out var item))
                    throw new ArgumentException($"Category '{category.Id}', DropGroups: unknown ItemId '{member.ItemId}'.");
                if (item.CategoryId != category.Id)
                    throw new ArgumentException($"Category '{category.Id}', DropGroups: '{member.ItemId}' belongs to '{item.CategoryId}'.");
                if (!members.Add(member.ItemId))
                    throw new ArgumentException($"Category '{category.Id}', DropGroups: duplicate ItemId '{member.ItemId}'.");
            }
            return items;
        });
    }

    private static void RequireVersion(JObject document) => GameDataVersion.Require(document);
}
