using System;
using Godot;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.UiSystem.Items;

internal static class ItemCellAppearance
{
    private static readonly Color ShipSystemTint = new(.08f, .86f, .72f, .22f);
    private static readonly Color WeaponAndUtilityTint = new(1f, .6f, .16f, .23f);
    private static readonly Color HightechTint = new(.74f, .4f, 1f, .25f);
    private static readonly Color MaterialFrame = new("e6e6e6");

    private static readonly Color[] TierColors =
    [
        default, new("b8c5d1"), new("65df94"), new("58b5ff"), new("cc8aff"), new("ffc65c")
    ];

    internal static int Tier(ItemEntity item) => Tier(item.ItemDefinition, item.Quality);

    private static int Tier(ItemDefinition definition, IngredientQualityDefinition? quality) =>
        definition is IngredientItemDefinition ingredient && quality != null
            ? EquipmentUpgradeRules.Qualities(ingredient).GetIndexById(quality.Id) + 1
            : definition.Tier ?? 0;

    private static Color TierColor(int tier) => tier < TierColors.Length
        ? TierColors[tier] : Color.FromHsv(tier * .618034f % 1f, .6f, 1f);

    internal static IconDecoration For(ItemDefinition definition, IngredientQualityDefinition? quality = null)
    {
        var tint = definition switch
        {
            EngineItemDefinition or ReactorItemDefinition or BatteryItemDefinition or
                RadarScannerItemDefinition or ToolFixtureItemDefinition => ShipSystemTint,
            WeaponItemDefinition or ConsumableItemDefinition or PsionicRuntimeItemDefinition or
                ToolItemDefinition => WeaponAndUtilityTint,
            HightechItemDefinition => HightechTint,
            _ => default
        };
        var frame = definition is MaterialItemDefinition ? MaterialFrame : TierColor(Tier(definition, quality));
        return new IconDecoration(tint, frame);
    }

    internal static IconDecoration For(ItemEntity item)
    {
        var appearance = For(item.ItemDefinition, item.Quality);
        var upgrades = item.Upgrades;
        if (upgrades.Count == 0) return appearance;

        var markers = new (bool Diamond, Color Color)[upgrades.Count];
        var highest = 0;
        for (var i = 0; i < upgrades.Count; i++)
        {
            var upgrade = upgrades[i];
            var tier = Tier(upgrade.Ingredient, upgrade.Quality);
            highest = Math.Max(highest, tier);
            markers[i] = (upgrade.Ingredient is ShardItemDefinition, TierColor(tier));
        }
        return appearance with { InnerFrame = TierColor(highest), Markers = markers };
    }
}
