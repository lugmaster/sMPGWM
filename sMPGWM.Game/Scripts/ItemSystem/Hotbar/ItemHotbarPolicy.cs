namespace sMPGWM.Scripts.ItemSystem.Hotbar;

internal static class ItemHotbarPolicy
{
    public static bool IsEquipped(EquipmentSystem.IEquipmentView equipment, string definitionId)
    {
        var items = equipment.EquipmentSnapshot.EquippedConsumables;
        for (var i = 0; i < items.Count; i++)
            if (items[i] == definitionId) return true;
        return false;
    }

    public static bool IsConsumable(ItemDefinition item) =>
        item is ConsumableItemDefinition && item.CategoryId is "drone" or "kit";
}
