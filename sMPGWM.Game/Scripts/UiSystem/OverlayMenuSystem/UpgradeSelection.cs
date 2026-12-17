using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

internal sealed class UpgradeSelection(ItemEntity target)
{
    private readonly List<ItemEntity> _ingredients = new();
    private readonly List<Option> _options = new();
    private readonly List<Slot> _slots = new();
    internal ItemEntity Target { get; } = target;
    internal EquipmentTierDefinition Tier { get; } = GameplayDefinitions.Current.EquipmentTiers.GetByTier(target.BaseDefinition.Tier!.Value);
    internal IReadOnlyList<ItemEntity> Ingredients => _ingredients;
    internal IReadOnlyList<Option> Options => _options;
    internal int Capacity => _slots.Count;
    internal int Allocated { get; private set; }

    internal sealed class Option(EquipmentModifierDefinition modifier, int tier)
    {
        internal EquipmentModifierDefinition Modifier { get; } = modifier;
        internal int Tier { get; } = tier;
        internal int Amount { get; set; }
        internal int Capacity { get; set; }
    }

    internal sealed class Slot(ItemEntity source, Option[] choices)
    {
        internal ItemEntity Source { get; } = source;
        internal Option[] Choices { get; } = choices;
        internal Option? Selected;
        internal bool Visited;
    }

    internal int Count(bool shard)
    {
        var count = 0;
        foreach (var item in _ingredients)
            if ((item.BaseDefinition is ShardItemDefinition) == shard) count++;
        return count;
    }

    internal bool Accepts(ItemEntity item)
    {
        if (item.BaseDefinition is not IngredientItemDefinition ingredient || item.Quality == null) return false;
        var shard = ingredient is ShardItemDefinition;
        var remaining = (shard ? Tier.ShardSlots : Tier.StardustSlots) - Count(shard);
        foreach (var installed in Target.Upgrades)
            if ((installed.Ingredient is ShardItemDefinition) == shard) remaining--;
        if (remaining <= 0) return false;
        foreach (var selected in _ingredients)
            if (selected.Id == item.Id) return false;
        var modifiers = GameplayDefinitions.Current.Modifiers;
        for (var i = 0; i < ingredient.OfferedModifierIds.Count; i++)
        {
            var modifier = modifiers.GetById(ingredient.OfferedModifierIds[i]);
            if (EquipmentUpgradeRules.IsNative(Target.BaseDefinition, modifier.StatId)) return true;
        }
        return false;
    }

    internal bool Add(ItemEntity item)
    {
        if (!Accepts(item)) return false;
        _ingredients.Add(item);
        var ingredient = (IngredientItemDefinition)item.BaseDefinition;
        var modifiers = GameplayDefinitions.Current.Modifiers;
        foreach (var group in item.Quality!.ModifierSlots)
        {
            var choices = new List<Option>();
            for (var index = 0; index < ingredient.OfferedModifierIds.Count; index++)
            {
                var modifier = modifiers.GetById(ingredient.OfferedModifierIds[index]);
                if (!EquipmentUpgradeRules.IsNative(Target.BaseDefinition, modifier.StatId)) continue;
                var option = FindOrAdd(modifier, group.Tier);
                option.Capacity += group.Slots;
                choices.Add(option);
            }
            var pool = choices.ToArray();
            for (var i = 0; i < group.Slots; i++) _slots.Add(new Slot(item, pool));
        }
        return true;
    }

    private Option FindOrAdd(EquipmentModifierDefinition modifier, int tier)
    {
        foreach (var option in _options)
            if (option.Modifier == modifier && option.Tier == tier) return option;
        var added = new Option(modifier, tier);
        _options.Add(added);
        return added;
    }

    internal void Remove(ItemEntity item)
    {
        _ingredients.Remove(item);
        for (var i = _slots.Count - 1; i >= 0; i--)
        {
            var slot = _slots[i];
            if (slot.Source.Id != item.Id) continue;
            if (slot.Selected != null) { slot.Selected.Amount--; Allocated--; }
            foreach (var choice in slot.Choices)
                if (--choice.Capacity == 0) _options.Remove(choice);
            _slots.RemoveAt(i);
        }
    }

    internal bool CanAdd(Option option) => Allocate(option, false);

    internal void Increment(Option option)
    {
        if (!Allocate(option, true)) return;
        option.Amount++;
        Allocated++;
    }

    internal void Decrement(Option option)
    {
        for (var i = _slots.Count - 1; i >= 0; i--)
        {
            if (_slots[i].Selected != option) continue;
            _slots[i].Selected = null;
            option.Amount--;
            Allocated--;
            return;
        }
    }

    private bool Allocate(Option option, bool commit)
    {
        if (Allocated >= Capacity || option.Amount >= option.Capacity) return false;
        foreach (var slot in _slots) slot.Visited = false;
        return TryPlace(option, commit);
    }

    // Overlapping ingredient pools can require moving an earlier choice to another slot of the same tier.
    private bool TryPlace(Option option, bool commit)
    {
        foreach (var slot in _slots)
        {
            if (slot.Visited || slot.Selected == option || Array.IndexOf(slot.Choices, option) < 0) continue;
            slot.Visited = true;
            if (slot.Selected != null && !TryPlace(slot.Selected, commit)) continue;
            if (commit) slot.Selected = option;
            return true;
        }
        return false;
    }

    internal bool TryPreview(out ItemDefinition definition)
    {
        if (Allocated == 0) { definition = Target.ItemDefinition; return true; }
        var upgrades = new AppliedIngredient[Target.Upgrades.Count + _ingredients.Count];
        for (var i = 0; i < Target.Upgrades.Count; i++) upgrades[i] = Target.Upgrades[i];
        var offset = 0;
        for (var i = 0; i < _ingredients.Count; i++)
        {
            var item = _ingredients[i];
            var choices = new EquipmentModifierDefinition[EquipmentUpgradeRules.ModifierCount(item.Quality!)];
            for (var j = 0; j < choices.Length; j++) choices[j] = _slots[offset++].Selected?.Modifier!;
            upgrades[Target.Upgrades.Count + i] = new AppliedIngredient((IngredientItemDefinition)item.BaseDefinition, item.Quality!, choices);
        }
        return EquipmentUpgradeRules.TryPreview(Target.BaseDefinition, upgrades, out definition);
    }

    internal ItemEntityId[] IngredientIds()
    {
        var ids = new ItemEntityId[_ingredients.Count];
        for (var i = 0; i < ids.Length; i++) ids[i] = _ingredients[i].Id;
        return ids;
    }

    internal int[] ModifierIndices()
    {
        var indices = new int[_slots.Count];
        for (var i = 0; i < indices.Length; i++)
            indices[i] = GameplayDefinitions.Current.Modifiers.GetIndexById(_slots[i].Selected!.Modifier.Id);
        return indices;
    }
}
