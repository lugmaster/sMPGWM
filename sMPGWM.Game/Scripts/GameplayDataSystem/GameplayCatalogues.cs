using System.Collections.Generic;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.ConditionSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.GameplayDataSystem;

public sealed class GameplayCatalogues
{
    private static readonly ILoadout[] RequiredLoadouts = [new StartLoadout(), new AlienFighterLoadout()];

    public DefinitionSet<ItemCategoryDefinition> ItemCategories { get; }
    public DefinitionSet<ItemDefinition> Items { get; }
    public DefinitionSet<ShipDefinition> Ships { get; }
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

    internal GameplayCatalogues(AbilityDefinitions abilities, DefinitionSet<EffectDefinition> effects, DefinitionSet<BehaviourDefinition> behaviours,
        DefinitionSet<TargetingDefinition> targeting, DefinitionSet<BehaviourClassificationDefinition> classifications, DefinitionSet<StatDefinition> stats,
        DefinitionSet<ConditionDefinition> conditions, DefinitionSet<ProjectileDefinition> projectiles, DefinitionSet<DamageSourceDefinition> damageSources,
        DefinitionSet<ItemCategoryDefinition> itemCategories, DefinitionSet<ItemDefinition> items, DefinitionSet<ShipDefinition> ships)
    {
        ItemCategories = itemCategories; Items = items; Ships = ships;
        AbilityDefinitions = abilities; Effects = effects; Behaviours = behaviours; Targeting = targeting;
        Classifications = classifications; Stats = stats; Conditions = conditions;
        Projectiles = projectiles; DamageSources = damageSources;
        GameplayCatalogueValidator.Validate(this);
        GameplayCatalogueValidator.ValidateItems(this, Items.All);
        CatalogueParser.WithSource(GameplayCatalogueLoader.ShipSource, () =>
        {
            EquipmentDefinitionValidator.Validate(Ships.All, Items.All);
            return true;
        });
        foreach (var loadout in RequiredLoadouts) loadout.ValidateDefinitions(Items);
        foreach (var item in Items.All)
        {
            EquipmentStatCalculator.Precompile(item);
            WeaponSystem.WeaponDefinitionCompiler.Prepare(item);
        }
        AbilityDefinitions.Prepare(this);
        SupportDiagnostics = AbilityDefinitions.GetSupportDiagnostics(Items.All);
    }
}
