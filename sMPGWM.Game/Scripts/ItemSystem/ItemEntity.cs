using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace sMPGWM.Scripts.ItemSystem;

public sealed record ItemEntity
{
    // Keep ordinary stacks compact when crafting replaces their count.
    internal sealed class ItemDetails(ItemDefinition baseDefinition, IngredientQualityDefinition? quality,
        IReadOnlyList<AppliedIngredient> upgrades, WeaponSystem.WeaponExecutionPlan? plan)
    {
        internal readonly ItemDefinition BaseDefinition = baseDefinition;
        internal readonly IngredientQualityDefinition? Quality = quality;
        internal readonly IReadOnlyList<AppliedIngredient> Upgrades = upgrades;
        internal readonly WeaponSystem.WeaponExecutionPlan? Plan = plan;
    }

    private readonly ItemDetails? _details;
    public ItemEntityId Id { get; }
    public ItemDefinition BaseDefinition => _details?.BaseDefinition ?? ItemDefinition;
    public ItemDefinition ItemDefinition { get; }
    public IngredientQualityDefinition? Quality => _details?.Quality;
    public IReadOnlyList<AppliedIngredient> Upgrades => _details?.Upgrades ?? Array.Empty<AppliedIngredient>();
    public string DefinitionId => ItemDefinition.Id;
    public int Count { get; }
    public WeaponSystem.WeaponExecutionPlan? WeaponExecutionPlan => _details?.Plan;
    public WeaponSystem.WeaponRuntimeState? WeaponRuntimeState { get; internal set; }
    public ToolSystem.ToolRuntimeState? ToolRuntimeState { get; internal set; }

    // Mutable execution state is not part of item placement/value equality.
    public bool Equals(ItemEntity? other) => ReferenceEquals(this, other) || other != null && Id == other.Id &&
        BaseDefinition == other.BaseDefinition && Count == other.Count && Quality == other.Quality && SameUpgrades(other);
    public override int GetHashCode() => HashCode.Combine(Id, BaseDefinition, Count, Quality, Upgrades.Count);

    internal bool SameUpgrades(ItemEntity other)
    {
        if (ReferenceEquals(_details, other._details)) return true;
        if (Upgrades.Count != other.Upgrades.Count) return false;
        for (var i = 0; i < Upgrades.Count; i++)
            if (Upgrades[i] != other.Upgrades[i]) return false;
        return true;
    }

    internal ItemEntity Copy() => this with
    {
        WeaponRuntimeState = WeaponRuntimeState?.Capture(),
        ToolRuntimeState = ToolRuntimeState?.Capture()
    };

    internal ItemEntity(ItemEntityId id, ItemDefinition definition, int count, IngredientQualityDefinition? quality = null)
        : this(id, definition, count, quality ?? (definition is IngredientItemDefinition ingredient
            ? EquipmentUpgradeRules.Qualities(ingredient).All[0] : null), Array.Empty<AppliedIngredient>(), definition) { }

    private ItemEntity(ItemEntityId id, ItemDefinition baseDefinition, int count, IngredientQualityDefinition? quality,
        IReadOnlyList<AppliedIngredient> upgrades, ItemDefinition definition)
    {
        Id = id;
        ItemDefinition = definition;
        Count = count;
        if (quality != null || upgrades.Count != 0 || definition is WeaponItemDefinition)
            _details = new ItemDetails(baseDefinition, quality, upgrades, WeaponSystem.WeaponDefinitionCompiler.Prepare(definition));
        if (definition is WeaponItemDefinition weapon) WeaponRuntimeState = new(weapon.Supply);
        if (definition is ToolItemDefinition) ToolRuntimeState = new();
    }

    internal static bool TryCreate(ItemEntityId id, ItemDefinition baseDefinition, int count,
        IngredientQualityDefinition? quality, IReadOnlyList<AppliedIngredient> upgrades,
        [NotNullWhen(true)] out ItemEntity? entity)
    {
        entity = null;
        if (id == default || count <= 0 || count > baseDefinition.StackLimit) return false;
        if (baseDefinition is IngredientItemDefinition ingredient)
        {
            if (quality == null || !EquipmentUpgradeRules.Qualities(ingredient).TryGetById(quality.Id, out var known) ||
                !ReferenceEquals(known, quality)) return false;
        }
        else if (quality != null) return false;
        if (upgrades.Count == 0)
        {
            entity = new ItemEntity(id, baseDefinition, count, quality);
            return true;
        }
        if (count != 1 || !EquipmentUpgradeRules.TryApply(baseDefinition, upgrades, out var effective)) return false;
        var copy = new AppliedIngredient[upgrades.Count];
        for (var i = 0; i < copy.Length; i++) copy[i] = upgrades[i];
        entity = new ItemEntity(id, baseDefinition, count, null, Array.AsReadOnly(copy), effective);
        return true;
    }
}
