using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Scripts.ItemSystem;

internal static class ItemCatalogueLoader
{
    internal static readonly CatalogueSource CategorySource =
        new("item_category_definitions.yml", "item_category_schema.yml", "Categories", UserDirectory: "items/", DefaultDirectory: "items/");
    internal static readonly CatalogueSource TabSource =
        new("tab_category_definition.yml", "tab_category.schema.yml", "Tabs", UserDirectory: "items/", DefaultDirectory: "items/");

    internal static IReadOnlyList<CatalogueSource> ItemSources { get; } = Array.AsReadOnly(new CatalogueSource[]
    {
        Source("engine"), Source("hull"), Source("shield_generator"), Source("reactor"),
        Source("light_weapon"), Source("medium_weapon"), Source("heavy_weapon"), Source("consumable"),
        Source("resources"), Source("materials"), Source("products"), Source("battery"), Source("weapon_fixture"), Source("radar_scanner"),
        Source("tool_fixture"), Source("mining_laser"), Source("repairing_laser"),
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

    internal static DefinitionSet<ItemCategoryDefinition> LoadCategories(Func<CatalogueSource, JObject> read,
        Func<string, IconDefinition> resolveIcon)
    {
        var catalogue = new Catalogue<ItemCategoryDefinition>(CategorySource,
            row => ItemDefinitionParser.ParseCategory(row, resolveIcon));
        return new DefinitionSet<ItemCategoryDefinition>(CatalogueParser.Load(catalogue, source =>
        {
            var document = read(source);
            RequireVersion(document);
            return document;
        }), CategorySource);
    }

    internal static DefinitionSet<ItemDefinition> LoadItems(Func<CatalogueSource, JObject> read,
        DefinitionSet<ItemCategoryDefinition> categories, Func<string, IconDefinition> resolveIcon,
        PresentationCatalogues presentations)
    {
        var definitions = new List<ItemDefinition>();
        var sources = new Dictionary<string, CatalogueSource>(StringComparer.Ordinal);
        string? version = null;
        foreach (var source in ItemSources)
        {
            var catalogue = new Catalogue<ItemDefinition>(source,
                row =>
                {
                    var item = ItemDefinitionParser.ParseItem(row, categories.GetById, resolveIcon, presentations);
                    if (source.RootKey == "ShardDefinitions" && item is not ShardItemDefinition ||
                        source.RootKey == "StardustDefinitions" && item is not StardustItemDefinition)
                        throw new ArgumentException("CategoryId does not match the ingredient catalogue.");
                    return item;
                });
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
        return new DefinitionSet<ItemDefinition>(definitions.ToArray(), "items", sources);
    }

    private static void RequireVersion(JObject document) => GameDataVersion.Require(document);
}
