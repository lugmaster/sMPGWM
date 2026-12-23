using System.Collections.Generic;
using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.ConditionSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.GameplayDataSystem;

public sealed class GameplayCatalogues
{
    public MassClassDefinitions MassClasses { get; internal init; } = null!;
    public DefinitionSet<EquipmentModifierDefinition> Modifiers { get; internal init; } = null!;
    public DefinitionSet<EquipmentCategoryDefinition> EquipmentCategories { get; internal init; } = null!;
    public EquipmentTierDefinitions EquipmentTiers { get; internal init; } = null!;
    public DefinitionSet<IngredientQualityDefinition> ShardQualities { get; internal init; } = null!;
    public DefinitionSet<IngredientQualityDefinition> StardustQualities { get; internal init; } = null!;
    public DefinitionSet<CraftingRecipeDefinition> CraftingRecipes { get; internal init; } = null!;
    public DefinitionSet<StationLoadoutDefinition> StationLoadouts { get; internal init; } = null!;
    public TradingPolicyDefinition TradingPolicy { get; internal init; } = null!;
    public DefinitionSet<SpaceStationDefinition> SpaceStations { get; internal init; } = null!;
    public DefinitionSet<SpawningDefinition> SpawningDefinitions { get; internal init; } = null!;
    public DefinitionSet<TurretPresentationDefinition> TurretPresentations { get; internal init; } = null!;
    public DefinitionSet<SpaceStationPresentationDefinition> SpaceStationPresentations { get; internal init; } = null!;
    public SoundEffectDefinitions SoundEffects { get; internal init; } = null!;
    public DefinitionSet<ExplosionDefinition> Explosions { get; internal init; } = null!;
    public DefinitionSet<LoadoutDefinition> Loadouts { get; internal init; } = null!;
    public DefinitionSet<StartingInventoryDefinition> StartingInventories { get; internal init; } = null!;
    public DefinitionSet<ItemDropPresentationDefinition> ItemDropPresentations { get; internal init; } = null!;
    public DefinitionSet<ItemCategoryDefinition> ItemCategories { get; }
    public DefinitionSet<ItemTabDefinition> ItemTabs { get; internal init; } = null!;
    public DefinitionSet<ItemDefinition> Items { get; }
    public DefinitionSet<ShipDefinition> Ships { get; }
    public DefinitionSet<ShipPresentationDefinition> ShipPresentations { get; internal init; } = null!;
    public IReadOnlyList<string> SupportDiagnostics { get; }
    public AbilityDefinitions AbilityDefinitions { get; }
    public DefinitionSet<EffectDefinition> Effects { get; }
    public DefinitionSet<BehaviourDefinition> Behaviours { get; }
    public DefinitionSet<TargetingDefinition> Targeting { get; }
    public DefinitionSet<BehaviourClassificationDefinition> Classifications { get; }
    public DefinitionSet<StatDefinition> Stats { get; }
    public DefinitionSet<ConditionDefinition> Conditions { get; }
    public DefinitionSet<ProjectileDefinition> Projectiles { get; }
    public DefinitionSet<DamageSourceDefinition> DamageSources { get; }
    public DefinitionSet<WeaponPresentationDefinition> WeaponPresentations { get; }
    public DefinitionSet<ToolPresentationDefinition> ToolPresentations { get; }

    internal GameplayCatalogues(AbilityDefinitions abilities, DefinitionSet<EffectDefinition> effects, DefinitionSet<BehaviourDefinition> behaviours,
        DefinitionSet<TargetingDefinition> targeting, DefinitionSet<BehaviourClassificationDefinition> classifications, DefinitionSet<StatDefinition> stats,
        DefinitionSet<ConditionDefinition> conditions, DefinitionSet<ProjectileDefinition> projectiles, DefinitionSet<DamageSourceDefinition> damageSources,
        PresentationCatalogues presentations, DefinitionSet<ItemCategoryDefinition> itemCategories,
        DefinitionSet<ItemDefinition> items, DefinitionSet<ShipDefinition> ships)
    {
        ItemCategories = itemCategories; Items = items; Ships = ships;
        AbilityDefinitions = abilities; Effects = effects; Behaviours = behaviours; Targeting = targeting;
        Classifications = classifications; Stats = stats; Conditions = conditions;
        Projectiles = projectiles; DamageSources = damageSources;
        WeaponPresentations = presentations.Weapons;
        ToolPresentations = presentations.Tools;
        GameplayCatalogueValidator.Validate(this);
        GameplayCatalogueValidator.ValidateItems(this, Items.All);
        CatalogueParser.WithSource(GameplayCatalogueLoader.ShipSource, () =>
        {
            EquipmentDefinitionValidator.Validate(Ships.All, Items.All);
            return true;
        });
        foreach (var item in Items.All)
        {
            EquipmentStatCalculator.Precompile(item);
            WeaponSystem.WeaponDefinitionCompiler.Prepare(item);
        }
        AbilityDefinitions.Prepare(this);
        GameplayCatalogueValidator.ValidateEnemies(this);
        SupportDiagnostics = AbilityDefinitions.GetSupportDiagnostics(Items.All);
    }

    internal void ValidateLoadouts()
    {
        CatalogueParser.WithSource(LoadoutCatalogueLoader.LoadoutSource, () =>
        {
            foreach (var loadout in Loadouts.All)
            {
                if (!StartingInventories.TryGetById(loadout.StartingInventoryId, out _))
                    throw new System.ArgumentException($"Loadout '{loadout.Id}' references unknown starting inventory '{loadout.StartingInventoryId}'.");
                LoadoutDefinitionValidator.Validate(loadout, Items);
                LoadoutDefinitionValidator.ValidateAbilities(loadout, this);
            }
            return true;
        });
        CatalogueParser.WithSource(LoadoutCatalogueLoader.InventorySource, () =>
        {
            foreach (var inventory in StartingInventories.All) LoadoutDefinitionValidator.Validate(inventory, Items, this);
            return true;
        });
    }
}
