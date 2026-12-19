using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.UiSystem.Items;

internal static class ItemIconResolver
{
    private static Texture2D? _placeholder;

    internal static Texture2D Ability(AbilityDefinition definition, bool active = false) =>
        (active ? definition.ActiveIcon : null)?.IconTexture ??
        (definition.Icon ?? IconsOne.Software.WarningSignCircleQuestionMarkHelp).IconTexture;

    internal static Texture2D Item(ItemDefinition definition, bool active = false)
    {
        if (active && definition is ToolItemDefinition { ActiveIcon: { } activeIcon })
            return activeIcon.IconTexture;
        if (definition is ConsumableItemDefinition && definition.Abilities.Length == 1)
        {
            var data = GameplayDataSystem.GameplayDefinitions.Current;
            if (definition.Icon == data.ItemCategories.GetById(definition.CategoryId).Icon &&
                data.AbilityDefinitions.GetById(definition.Abilities[0].AbilityId).Icon is { } icon)
                return icon.IconTexture;
        }
        return definition.Icon!.IconTexture;
    }
    internal static Texture2D Category(ItemCategoryDefinition category) => category.Icon!.IconTexture;

    internal static Texture2D Placeholder()
    {
        if (_placeholder != null) return _placeholder;
        var image = Image.CreateEmpty(24, 24, false, Image.Format.Rgba8);
        image.Fill(new Color(0.55f, 0.57f, 0.6f));
        image.FillRect(new Rect2I(4, 4, 16, 16), new Color(0.28f, 0.3f, 0.33f));
        return _placeholder = ImageTexture.CreateFromImage(image);
    }
}
