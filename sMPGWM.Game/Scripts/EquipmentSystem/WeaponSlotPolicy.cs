using System.Collections.Generic;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.EquipmentSystem;

public static class WeaponSlotPolicy
{
    public const int MaxSlots = 2;

    public static bool IsWeaponCategory(string categoryId) =>
        categoryId is "light_weapon" or "medium_weapon" or "heavy_weapon";

    public static bool Accepts(string key, string categoryId, bool heavyUpgrade) => categoryId switch
    {
        "light_weapon" => true,
        "medium_weapon" => key != "weapon_2" || heavyUpgrade,
        "heavy_weapon" => key == "weapon_2" && heavyUpgrade,
        _ => false
    };

    public static bool HasHeavyUpgrade(IReadOnlyList<ItemEntity?> slots)
    {
        for (var i = 0; i < slots.Count; i++)
            if (slots[i]?.ItemDefinition is HightechItemDefinition { HeavyWeaponUpgrade: true }) return true;
        return false;
    }

    public static int Used(IReadOnlyList<ItemEntity?> slots)
    {
        var count = 0;
        for (var i = 0; i < slots.Count; i++)
            if (slots[i]?.ItemDefinition is WeaponItemDefinition) count++;
        return count;
    }
}
