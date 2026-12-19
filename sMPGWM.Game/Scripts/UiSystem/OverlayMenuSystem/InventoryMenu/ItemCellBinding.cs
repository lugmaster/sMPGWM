using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

internal sealed record ItemCellBinding(ItemCellAddress Location, ItemEntity? Entity, long Revision, int? HotbarPosition = null)
{
    internal string? ShortcutName { get; init; }
    internal bool IsShortcut => ShortcutName != null;
    internal string? AbilityId { get; init; }
    internal static ItemCellBinding Shortcut(string key, ItemEntity module, long revision, string name, string? abilityId = null) =>
        new(ItemCellAddress.Equipment(key), module, revision) { ShortcutName = name, AbilityId = abilityId };
    internal ItemEntityId? ModuleId { get; init; }
    internal int? RuntimeSlot { get; init; }
    internal static ItemCellBinding Runtime(string key, ItemEntity module, int slot, long revision) =>
        new(ItemCellAddress.Equipment(key), module.RuntimeSlots[slot], revision) { ModuleId = module.Id, RuntimeSlot = slot };
    internal string? ConsumableId { get; init; }
    internal bool IsConsumableCell => ConsumableId != null;
    internal static ItemCellBinding Consumable(string id, long revision, string? shortcutName = null) =>
        new(default, null, revision) { ConsumableId = id, ShortcutName = shortcutName };
    internal int? VisualSlot { get; init; }
    internal int Address => Location.InventoryAddress ?? -1;
    internal string? SlotKey => Location.EquipmentSlotKey;
    internal bool IsHotbar => HotbarPosition.HasValue;
    internal static ItemCellBinding Bag(int address, ItemEntity? entity, long revision) =>
        new(ItemCellAddress.Inventory(address), entity, revision);
    internal static ItemCellBinding Equipment(string key, ItemEntity? entity, long revision) =>
        new(ItemCellAddress.Equipment(key), entity, revision);
    internal static ItemCellBinding Hotbar(int position, long revision) => new(default, null, revision, position);
}
