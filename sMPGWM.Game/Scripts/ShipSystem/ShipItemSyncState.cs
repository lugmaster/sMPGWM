using System.Collections.Generic;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.ShipSystem;

internal sealed record ShipItemSyncState(ulong InventoryIdentity, ulong EquipmentIdentity,
    long InventoryRevision, long EquipmentRevision, ItemEntity?[] InventorySlots,
    ItemEntity?[] EquipmentSlots, WeaponGroupConfiguration Groups, IReadOnlyList<string> EquippedConsumables);
