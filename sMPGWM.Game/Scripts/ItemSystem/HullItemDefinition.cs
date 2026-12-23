using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.ItemSystem;

public sealed record HullItemDefinition(string id, string displayName, string categoryName, string description,
    bool canStack, int stackLimit, IconDefinition icon)
    : ItemDefinition(id, displayName, categoryName, description, canStack, stackLimit, icon)
{
    public required double Armor { get; init; }

    internal static bool IsHullCategory(string categoryId) =>
        categoryId is "light_hull" or "medium_hull" or "heavy_hull";
}
