using System;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

internal static class InventoryFilter
{
    internal static bool Matches(ItemDefinition definition, string? category, int weaponFilter, string search) =>
        (category == null || (category == "weapons"
            ? (definition.CategoryId == "light_weapon" && weaponFilter is 0 or 1) ||
              (definition.CategoryId == "medium_weapon" && weaponFilter is 0 or 2) ||
              (definition.CategoryId == "heavy_weapon" && weaponFilter is 0 or 3)
            : GameplayDefinitions.Current.ItemCategories.GetById(definition.CategoryId).TabCategoryId == category)) &&
        definition.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase);
}
