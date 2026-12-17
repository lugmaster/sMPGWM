using System;
using System.Collections.Generic;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.EquipmentSystem;

public sealed class EquipmentSnapshot
{
    public long Revision { get; }
    public WeaponGroupConfiguration WeaponGroupConfiguration { get; }
    public IReadOnlyList<ItemEntity?> Slots { get; }
    public IReadOnlyList<string> EquippedConsumables { get; }
    public int MaxWeaponSlots => WeaponSlotPolicy.MaxSlots;
    public int UsedWeaponSlots { get; }
    public int FreeWeaponSlots => MaxWeaponSlots - UsedWeaponSlots;
    public int MaxToolSlots { get; }
    public int UsedToolSlots { get; }
    public int FreeToolSlots => MaxToolSlots - UsedToolSlots;

    internal EquipmentSnapshot(long revision, ItemEntity?[] slots, WeaponGroupConfiguration? groups = null)
        : this(revision, slots, groups ?? WeaponGroupConfiguration.Empty, Array.Empty<string>()) { }

    internal EquipmentSnapshot(long revision, ItemEntity?[] slots, WeaponGroupConfiguration weaponGroups, IReadOnlyList<string> equippedConsumables)
    {
        WeaponGroupConfiguration = weaponGroups;
        Revision = revision;
        Slots = Array.AsReadOnly((ItemEntity?[])slots.Clone());
        EquippedConsumables = equippedConsumables;
        UsedWeaponSlots = WeaponSlotPolicy.Used(slots);
        MaxToolSlots = ToolSlotPolicy.Capacity(slots);
        UsedToolSlots = ToolSlotPolicy.Used(slots) + equippedConsumables.Count;
    }
}
