using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.EconomySystem;
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.ConditionSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Scripts.WorldSystem;

using static sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitionParser;

namespace sMPGWM.Scripts.GameplayDataSystem;

public static class GameplayCatalogueLoader
{
    private static readonly Catalogue<MassClassDefinition> MassClasses = new(
        new("mass_classes.yml", "mass_classes.schema.yml", "MassClasses"), MassClassDefinition.Parse);
    internal static readonly CatalogueSource ExplosionSource = new("explosion_definitions.yml",
        "explosion_definitions.schema.yml", "ExplosionDefinitions");
    internal static readonly CatalogueSource SpaceStationPresentationSource = new("space_station_presentations.yml",
        "space_station_presentations.schema.yml", "SpaceStationPresentations");
    internal static readonly CatalogueSource SpaceStationSource = new("space_station_definitions.yml", "space_station_schema.yml", "SpaceStations");
    internal static readonly CatalogueSource SpawningDefinitionSource = new("spawning_definition.yml",
        "spawning_definition.schema.yml", "SpawningDefinitions");
    internal static readonly CatalogueSource TurretPresentationSource = new("turret_presentations.yml",
        "turret_presentations.schema.yml", "TurretPresentations");

    internal static readonly CatalogueSource ShipPresentationSource = new("ship_presentations.yml",
        "ship_presentations.schema.yml", "ShipPresentations", UserDirectory: "ships/");
    internal static readonly CatalogueSource ShipSource = new("ship_definitions.yml", "ship_schema.yml", "Ships",
        IdentityField: "Name", UserDirectory: "ships/");
    internal static readonly CatalogueSource EnemySource = new("enemies.yml", "enemies.schema.yml", "Enemies",
        IdentityField: "Name", UserDirectory: "ships/");

    internal static (SoundEffectDefinitions Sounds, DefinitionSet<ExplosionDefinition> Explosions)
        LoadExplosions(Func<CatalogueSource, JObject> read, Func<string, bool> textureAvailable)
    {
        var sounds = CatalogueParser.WithSource(SoundEffectDefinitions.Source,
            () => new SoundEffectDefinitions(read(SoundEffectDefinitions.Source)));
        var explosions = CatalogueParser.Load(new Catalogue<ExplosionDefinition>(ExplosionSource,
            row => ExplosionDefinition.Parse(row, textureAvailable, sounds)), read);
        return (sounds, new DefinitionSet<ExplosionDefinition>(explosions, ExplosionSource));
    }

    internal static (DefinitionSet<ShipDefinition> Ships, DefinitionSet<ShipPresentationDefinition> Presentations)
        LoadShips(Func<CatalogueSource, JObject> read, Func<string, bool> textureAvailable, WeaponCatalogues weapons,
            DefinitionSet<ExplosionDefinition> explosions, SoundEffectDefinitions sounds, DefinitionSet<ItemDefinition>? items = null)
    {
        var presentations = new DefinitionSet<ShipPresentationDefinition>(
            CatalogueParser.Load(new Catalogue<ShipPresentationDefinition>(ShipPresentationSource,
                row => ShipPresentationDefinition.Parse(row, textureAvailable, explosions, sounds)), read), ShipPresentationSource);
        var ships = CatalogueParser.Load(new Catalogue<ShipDefinition>(ShipSource,
            row => ShipDefinitionParser.Parse(row, presentations, items: items)), read);
        var enemies = CatalogueParser.Load(new Catalogue<ShipDefinition>(EnemySource,
            row => ShipDefinitionParser.Parse(row, presentations, weapons)), read);
        var sources = new Dictionary<string, CatalogueSource>(ships.Length + enemies.Length, StringComparer.Ordinal);
        foreach (var ship in ships) sources.Add(ship.Id, ShipSource);
        foreach (var enemy in enemies)
            if (!sources.TryAdd(enemy.Id, EnemySource))
                throw new CatalogueLoadException(EnemySource, $"Name: duplicate definition '{enemy.Id}' also declared in {ShipSource.UserPath}.");
        return (new DefinitionSet<ShipDefinition>([.. ships, .. enemies], "ships", sources), presentations);
    }

    internal static DefinitionSet<SpaceStationPresentationDefinition> LoadStationPresentations(
        Func<CatalogueSource, JObject> read, Func<string, bool> textureAvailable, DefinitionSet<ExplosionDefinition> explosions)
    {
        var presentations = new Catalogue<SpaceStationPresentationDefinition>(SpaceStationPresentationSource,
            row => SpaceStationPresentationDefinition.Parse(row, textureAvailable, explosions));
        return new(CatalogueParser.Load(presentations, read), SpaceStationPresentationSource);
    }

    internal static LoadResult<GameplayCatalogues> TryLoad(Func<CatalogueSource, JObject> read,
        Func<string, IconDefinition> resolveIcon, Func<string, bool> textureAvailable)
    {
        try { return LoadResult<GameplayCatalogues>.Success(Load(read, resolveIcon, textureAvailable)); }
        catch (CatalogueLoadException error)
        {
            return LoadResult<GameplayCatalogues>.Failure(new DataLoadError("Invalid gameplay definitions",
                error.Message, error.CatalogueSource.UserPath, error.CatalogueSource.SchemaPath, error));
        }
        catch (ArgumentException error)
        {
            return LoadResult<GameplayCatalogues>.Failure(new DataLoadError("Invalid gameplay definitions", error.Message, Exception: error));
        }
    }

    private static readonly Catalogue<AbilityDefinition> Abilities = new(
        new("ability_definitions.yml", "ability_schema.yml", "AbilityDefinitions"), Ability);
    private static readonly CatalogueSource EffectSource = new("effect_definitions.yml", "effect_definition_schema.yml", "EffectDefinitions");
    private static readonly CatalogueSource BehaviourSource = new("behaviour_definitions.yml", "behaviour_schema.yml", "BehaviourDefinitions");
    private static readonly Catalogue<TargetingDefinition> Targeting = new(
        new("targeting_definitions.yml", "targeting_schema.yml", "TargetingDefinitions"), r => new(
            Text(r, "Id"), Text(r, "DisplayName"), Text(r, "Description"),
            EnumValue<TargetKind>(r, "Kind"), EnumValue<TargetLifeState>(r, "LifeState"),
            (bool)r["MechanicalOnly"]!, OptionalNumber(r, "MaxRange"), OptionalNumber(r, "Radius")));
    private static readonly Catalogue<BehaviourClassificationDefinition> Classifications = new(
        new("behaviour_classification_definitions.yml", "behaviour_classification_schema.yml", "BehaviourClassifications"),
        r => new(Text(r, "Id"), Text(r, "DisplayName"), Text(r, "Description")));
    private static readonly Catalogue<StatDefinition> Stats = new(
        new("stat_definitions.yml", "stat_definition_schema.yml", "StatDefinitions"), r => new(
            Text(r, "Id"), Text(r, "DisplayName"), Text(r, "Description"), IsResource(Text(r, "Id"))));
    private static readonly Catalogue<ConditionDefinition> Conditions = new(
        new("conditions.yml", "condition_schema.yml", "Conditions"),
        r => new(Text(r, "Id"), Text(r, "DisplayName"), Text(r, "Description")));
    private static readonly Catalogue<ProjectileDefinition> Projectiles = new(
        new("projectile_definitions.yml", "projectile_schema.yml", "ProjectileDefinitions"), ProjectileDefinition.Parse);
    private static readonly Catalogue<DamageSourceDefinition> DamageSources = new(
        new("damage_sources.yml", "damage_source_schema.yml", "DamageSources"),
        DamageSourceDefinition.Parse);
    private static readonly Catalogue<WeaponArchetypeDefinition> WeaponArchetypes = new(
        new("weapon_archetypes.yml", "weapon_archetypes.schema.yml", "WeaponArchetypes"),
        row => new(Text(row, "Id"), Number(row, "SetBonusPercent")));

    internal static WeaponCatalogues LoadWeapons(Func<CatalogueSource, JObject> read,
        DefinitionSet<ExplosionDefinition> explosions, SoundEffectDefinitions sounds, Func<string, bool> textureAvailable)
    {
        var sources = new DefinitionSet<DamageSourceDefinition>(CatalogueParser.Load(DamageSources, read), DamageSources.Source);
        var projectiles = CatalogueParser.Load(Projectiles, read);
        var turrets = CatalogueParser.Load(new Catalogue<TurretPresentationDefinition>(TurretPresentationSource,
            row => TurretPresentationDefinition.Parse(row, textureAvailable)), read);
        return new(new PresentationCatalogues(read(PresentationCatalogues.Source), explosions, sounds),
            new DefinitionSet<TurretPresentationDefinition>(turrets, TurretPresentationSource),
            new DefinitionSet<ProjectileDefinition>(projectiles, Projectiles.Source), sources,
            new DefinitionSet<WeaponArchetypeDefinition>(CatalogueParser.Load(WeaponArchetypes, read), WeaponArchetypes.Source));
    }

    public static IReadOnlyList<CatalogueSource> Sources { get; } = Array.AsReadOnly(new[]
    {
        Abilities.Source, EffectSource, BehaviourSource, Targeting.Source, Classifications.Source,
        Stats.Source, MassClasses.Source, Conditions.Source, Projectiles.Source, DamageSources.Source, WeaponArchetypes.Source, PresentationCatalogues.Source,
        SoundEffectDefinitions.Source, ExplosionSource, ShipPresentationSource, SpaceStationPresentationSource, EnemySource,
        SpawningDefinitionSource, TurretPresentationSource, ItemCatalogueLoader.DropPresentationSource,
        EquipmentCatalogueLoader.ModifierSource, EquipmentCatalogueLoader.CategorySource, EquipmentCatalogueLoader.TierSource,
        EquipmentCatalogueLoader.ShardQualitySource, EquipmentCatalogueLoader.StardustQualitySource,
        LoadoutCatalogueLoader.LoadoutSource, LoadoutCatalogueLoader.InventorySource, CraftingCatalogueLoader.Source,
        EconomyCatalogueLoader.StationLoadoutSource, EconomyCatalogueLoader.TradingPolicySource
    });

    // The reader validates each document against its schema before returning it.
    internal static GameplayCatalogues Load(Func<CatalogueSource, JObject> read,
        Func<string, IconDefinition> resolveIcon, Func<string, bool> textureAvailable)
    {
        var tabs = ItemCatalogueLoader.LoadTabs(read, resolveIcon);
        var drops = ItemCatalogueLoader.LoadDropPresentations(read);
        var categories = ItemCatalogueLoader.LoadCategories(read, resolveIcon, drops);
        CatalogueParser.WithSource(ItemCatalogueLoader.CategorySource, () =>
        {
            foreach (var category in categories.All)
            {
                if (category.TabCategoryId != null && !tabs.TryGetById(category.TabCategoryId, out _))
                    throw new ArgumentException($"Category '{category.Id}' references unknown TabCategoryId '{category.TabCategoryId}'.");
                if ((category.Id is "drone" or "kit") != (category.TabCategoryId == "consumable"))
                    throw new ArgumentException($"Category '{category.Id}', TabCategoryId '{category.TabCategoryId}': only drone and kit belong in consumable.");
                if (category.Id == "psionic_runtime" && (category.TabCategoryId != "runtimes" || category.CanStack))
                    throw new ArgumentException($"Category '{category.Id}' requires TabCategoryId 'runtimes' and cannot stack.");
            }
            return true;
        });
        var (sounds, explosions) = LoadExplosions(read, textureAvailable);
        var weapons = LoadWeapons(read, explosions, sounds, textureAvailable);
        var items = ItemCatalogueLoader.LoadItems(read, categories, resolveIcon, weapons);
        var (ships, shipPresentations) = LoadShips(read, textureAvailable, weapons, explosions, sounds, items);
        var spawningDefinitions = new DefinitionSet<SpawningDefinition>(CatalogueParser.Load(
            new Catalogue<SpawningDefinition>(SpawningDefinitionSource, row => SpawningDefinition.Parse(row, ships)), read),
            SpawningDefinitionSource);
        var stationPresentations = LoadStationPresentations(read, textureAvailable, explosions);
        var loadouts = LoadoutCatalogueLoader.LoadLoadouts(read);
        var inventories = LoadoutCatalogueLoader.LoadInventories(read);
        var conditions = new DefinitionSet<ConditionDefinition>(CatalogueParser.Load(Conditions, read), Conditions.Source);
        if (!conditions.TryGetById(ShipRuntime.EnemyStandby, out _))
            throw new CatalogueLoadException(Conditions.Source, $"Enemy ships require the '{ShipRuntime.EnemyStandby}' condition.");
        var catalogues = new GameplayCatalogues(
            new AbilityDefinitions(CatalogueParser.Load(Abilities, read), Abilities.Source),
            new DefinitionSet<EffectDefinition>(CatalogueParser.Load(new Catalogue<EffectDefinition>(EffectSource,
                row => Effect(row, weapons.DamageSources)), read), EffectSource),
            new DefinitionSet<BehaviourDefinition>(CatalogueParser.Load(new Catalogue<BehaviourDefinition>(BehaviourSource,
                row => Behaviour(row, weapons.DamageSources)), read), BehaviourSource),
            new DefinitionSet<TargetingDefinition>(CatalogueParser.Load(Targeting, read), Targeting.Source),
            new DefinitionSet<BehaviourClassificationDefinition>(CatalogueParser.Load(Classifications, read), Classifications.Source),
            new DefinitionSet<StatDefinition>(CatalogueParser.Load(Stats, read), Stats.Source),
            conditions,
            weapons.Projectiles, weapons.DamageSources, weapons.Presentations, categories, items, ships)
        {
            SoundEffects = sounds,
            Explosions = explosions,
            ShipPresentations = shipPresentations,
            SpawningDefinitions = spawningDefinitions,
            TurretPresentations = weapons.TurretPresentations,
            MassClasses = CatalogueParser.WithSource(MassClasses.Source,
                () => new MassClassDefinitions(CatalogueParser.Load(MassClasses, read))),
            SpaceStationPresentations = stationPresentations,
            Modifiers = EquipmentCatalogueLoader.LoadModifiers(read),
            EquipmentCategories = EquipmentCatalogueLoader.LoadCategories(read),
            EquipmentTiers = EquipmentCatalogueLoader.LoadTiers(read),
            ShardQualities = EquipmentCatalogueLoader.LoadQualities(EquipmentCatalogueLoader.ShardQualitySource, read),
            StardustQualities = EquipmentCatalogueLoader.LoadQualities(EquipmentCatalogueLoader.StardustQualitySource, read),
            CraftingRecipes = CraftingCatalogueLoader.Load(read, items, categories),
            SpaceStations = new DefinitionSet<SpaceStationDefinition>(
                CatalogueParser.Load(new Catalogue<SpaceStationDefinition>(SpaceStationSource,
                    row => SpaceStationDefinitionParser.Parse(row, resolveIcon, stationPresentations, items, spawningDefinitions)), read), SpaceStationSource),
            StationLoadouts = EconomyCatalogueLoader.LoadStationLoadouts(read),
            TradingPolicy = EconomyCatalogueLoader.LoadTradingPolicy(read),
            ItemTabs = tabs,
            ItemDropPresentations = drops,
            Loadouts = loadouts,
            StartingInventories = inventories
        };
        EquipmentCatalogueLoader.Validate(catalogues);
        catalogues.ValidateLoadouts();
        CatalogueParser.WithSource(SpaceStationSource, () =>
        {
            var recipeIndices = new Dictionary<string, int>(catalogues.CraftingRecipes.All.Count, StringComparer.Ordinal);
            for (var index = 0; index < catalogues.CraftingRecipes.All.Count; index++)
                recipeIndices.Add(catalogues.CraftingRecipes.All[index].Id, index);
            foreach (var station in catalogues.SpaceStations.All)
            {
                station.PrepareCraftingRecipes(recipeIndices, catalogues.CraftingRecipes.All);
                station.PrepareUpgrades(catalogues);
            }
            return true;
        });
        CatalogueParser.WithSource(EconomyCatalogueLoader.TradingPolicySource, () =>
        {
            foreach (var item in items.All)
                if (item is ResourceItemDefinition resource &&
                    ResourcePricing.SaleUnitPrice(resource, catalogues.TradingPolicy) > ResourcePricing.PurchaseUnitPrice(resource, catalogues.TradingPolicy))
                    throw new ArgumentException($"Resource {item.Id}: sale price exceeds purchase price.");
            return true;
        });
        return catalogues;
    }

}
