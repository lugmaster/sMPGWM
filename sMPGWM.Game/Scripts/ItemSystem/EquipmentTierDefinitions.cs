using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.ItemSystem;

public sealed class EquipmentTierDefinitions
{
    private readonly Dictionary<int, EquipmentTierDefinition> _byTier;
    public IReadOnlyList<EquipmentTierDefinition> All { get; }

    internal EquipmentTierDefinitions(EquipmentTierDefinition[] definitions)
    {
        var owned = (EquipmentTierDefinition[])definitions.Clone();
        _byTier = new Dictionary<int, EquipmentTierDefinition>(owned.Length);
        foreach (var definition in owned)
            if (!_byTier.TryAdd(definition.Tier, definition))
                throw new ArgumentException($"Duplicate equipment Tier '{definition.Tier}'.");
        All = Array.AsReadOnly(owned);
    }

    public EquipmentTierDefinition GetByTier(int tier) => _byTier.TryGetValue(tier, out var definition)
        ? definition : throw new KeyNotFoundException($"Unknown equipment Tier '{tier}'.");

    public bool TryGetByTier(int tier, out EquipmentTierDefinition definition) => _byTier.TryGetValue(tier, out definition!);
}
