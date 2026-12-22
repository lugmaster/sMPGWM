using System;
using System.Collections.Generic;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.EquipmentSystem;

/// <summary>Immutable fire-group membership for weapons, in equipment-slot order.</summary>
public sealed class WeaponGroupConfiguration
{
    public static WeaponGroupConfiguration Empty { get; } = new(Array.Empty<WeaponGroupBinding>());
    public IReadOnlyList<WeaponGroupBinding> Bindings { get; }
    internal int AssignedCount { get; }
    internal byte AssignedGroups { get; }
    internal byte SharedGroups { get; }

    public WeaponGroupConfiguration(IReadOnlyList<WeaponGroupBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        if (bindings.Count > WeaponSlotPolicy.MaxSlots) throw new ArgumentException("Too many weapon bindings.", nameof(bindings));
        var copy = new WeaponGroupBinding[bindings.Count];
        var previous = -1;
        for (var i = 0; i < copy.Length; i++)
        {
            var binding = bindings[i];
            if (binding.Slot <= previous || binding.Slot >= ItemContainer.MaxCapacity || binding.Item == default)
                throw new ArgumentException("Weapon bindings must have identities and unique, ordered slots.", nameof(bindings));
            copy[i] = binding;
            AssignedGroups |= binding.Mask;
            if (binding.Mask != 0) AssignedCount++;
            previous = binding.Slot;
        }
        if (copy.Length == 2) SharedGroups = (byte)(copy[0].Mask & copy[1].Mask);
        Bindings = Array.AsReadOnly(copy);
    }

    internal static bool CanShare(IReadOnlyList<ItemEntity?> slots, WeaponGroupBinding first, WeaponGroupBinding second) =>
        slots[first.Slot]?.ItemDefinition is WeaponItemDefinition left &&
        slots[second.Slot]?.ItemDefinition is WeaponItemDefinition right && left.CanPairWith(right);

    internal int BlockedGroups(IReadOnlyList<ItemEntity?> slots, int slot)
    {
        if (Bindings.Count != 2 || CanShare(slots, Bindings[0], Bindings[1])) return 0;
        return Bindings[0].Slot == slot ? Bindings[1].Mask : Bindings[0].Mask;
    }

    public bool TryGetBinding(int slot, ItemEntityId identity, out WeaponGroupBinding binding)
    {
        for (var i = 0; i < Bindings.Count; i++)
        {
            var candidate = Bindings[i];
            if (candidate.Slot != slot || candidate.Item != identity) continue;
            binding = candidate;
            return true;
        }
        binding = default;
        return false;
    }

    internal bool SameAs(WeaponGroupConfiguration other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (Bindings.Count != other.Bindings.Count) return false;
        for (var i = 0; i < Bindings.Count; i++)
            if (Bindings[i] != other.Bindings[i]) return false;
        return true;
    }
}
