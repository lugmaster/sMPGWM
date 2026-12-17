using System;
using sMPGWM.Scripts.AbilitySystem;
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
        internal readonly ItemEntity?[] Runtimes = baseDefinition.RuntimeSlots is { } slots ? new ItemEntity?[slots.Count] : [];
        internal readonly long[] Deadlines = baseDefinition.Abilities.Length > 0 && baseDefinition is not ConsumableItemDefinition
            ? new long[baseDefinition.Abilities.Length] : [];
    }

    private ItemDetails? _details;
    internal ItemEntity?[] RuntimeSlots => _details?.Runtimes ?? Array.Empty<ItemEntity?>();
    internal long[] CooldownDeadlineTicks => _details?.Deadlines ?? Array.Empty<long>();

    public int AbilityCount
    {
        get
        {
            var count = ItemDefinition.Abilities.Length;
            foreach (var runtime in RuntimeSlots)
                if (runtime != null) count++;
            return count;
        }
    }

    public AbilitySourceEntry GetAbility(int ordinal)
    {
        if ((uint)ordinal < ItemDefinition.Abilities.Length) return ItemDefinition.Abilities[ordinal];
        ordinal -= ItemDefinition.Abilities.Length;
        foreach (var runtime in RuntimeSlots)
            if (runtime != null && ordinal-- == 0) return runtime.ItemDefinition.Abilities[0];
        throw new ArgumentOutOfRangeException(nameof(ordinal));
    }

    public bool TryGetAbility(string abilityId, [NotNullWhen(true)] out ItemEntity? source, out int index)
    {
        for (index = 0; index < ItemDefinition.Abilities.Length; index++)
            if (ItemDefinition.Abilities[index].AbilityId == abilityId)
            {
                source = this;
                return true;
            }
        foreach (var runtime in RuntimeSlots)
            if (runtime != null && runtime.ItemDefinition.Abilities[0].AbilityId == abilityId)
            {
                source = runtime;
                index = 0;
                return true;
            }
        source = null;
        index = -1;
        return false;
    }

    internal bool SameRuntimes(ItemEntity other)
    {
        if (RuntimeSlots.Length != other.RuntimeSlots.Length) return false;
        for (var i = 0; i < RuntimeSlots.Length; i++)
            if (RuntimeSlots[i]?.Id != other.RuntimeSlots[i]?.Id ||
                RuntimeSlots[i]?.DefinitionId != other.RuntimeSlots[i]?.DefinitionId) return false;
        return true;
    }

    internal bool CanInstall(int slot, ItemDefinition definition)
    {
        if ((uint)slot >= RuntimeSlots.Length || ItemDefinition.RuntimeSlots?.Accepts(definition) != true) return false;
        var skill = definition.Abilities[0].AbilityId;
        foreach (var entry in ItemDefinition.Abilities)
            if (entry.AbilityId == skill) return false;
        for (var i = 0; i < RuntimeSlots.Length; i++)
            if (i != slot && RuntimeSlots[i] is { } other &&
                (other.DefinitionId == definition.Id || other.ItemDefinition.Abilities[0].AbilityId == skill))
                return false;
        return true;
    }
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
        BaseDefinition == other.BaseDefinition && Count == other.Count && Quality == other.Quality && SameUpgrades(other) && SameRuntimes(other);
    public override int GetHashCode() => HashCode.Combine(Id, BaseDefinition, Count, Quality, Upgrades.Count);

    internal bool SameUpgrades(ItemEntity other)
    {
        if (ReferenceEquals(_details, other._details)) return true;
        if (Upgrades.Count != other.Upgrades.Count) return false;
        for (var i = 0; i < Upgrades.Count; i++)
            if (Upgrades[i] != other.Upgrades[i]) return false;
        return true;
    }

    internal ItemEntity Copy()
    {
        var copy = this with
        {
            WeaponRuntimeState = WeaponRuntimeState?.Capture(),
            ToolRuntimeState = ToolRuntimeState?.Capture()
        };
        if (CooldownDeadlineTicks.Length != 0 || RuntimeSlots.Length != 0)
        {
            copy._details = new(BaseDefinition, Quality, Upgrades, WeaponExecutionPlan);
            copy.CopyAbilitiesFrom(this);
        }
        return copy;
    }

    internal void CopyAbilitiesFrom(ItemEntity original)
    {
        original.CooldownDeadlineTicks.CopyTo(CooldownDeadlineTicks, 0);
        for (var slot = 0; slot < RuntimeSlots.Length; slot++)
            RuntimeSlots[slot] = original.RuntimeSlots[slot]?.Copy();
    }

    internal ItemEntity(ItemEntityId id, ItemDefinition definition, int count, IngredientQualityDefinition? quality = null)
        : this(id, definition, count, quality ?? (definition is IngredientItemDefinition ingredient
            ? EquipmentUpgradeRules.Qualities(ingredient).All[0] : null), Array.Empty<AppliedIngredient>(), definition) { }

    private ItemEntity(ItemEntityId id, ItemDefinition baseDefinition, int count, IngredientQualityDefinition? quality,
        IReadOnlyList<AppliedIngredient> upgrades, ItemDefinition definition)
    {
        Id = id;
        ItemDefinition = definition;
        Count = count;
        if (quality != null || upgrades.Count != 0 || definition is WeaponItemDefinition ||
            definition.RuntimeSlots != null || definition.Abilities.Length != 0 && definition is not ConsumableItemDefinition)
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
