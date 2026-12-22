using sMPGWM.Scripts.GameplayDataSystem;


using Godot;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using ClickableIcon = sMPGWM.Scripts.UtilitySystem.UiComponents.ClickableIcon;

namespace sMPGWM.Scripts.UiSystem.Items;

internal sealed class ItemVisuals
{
    internal void Apply(ClickableIcon icon, ItemEntity? entity, string emptyTooltip = "")
    {
        icon.DisplayModulate = Colors.White;
        icon.Modulate = Colors.White;
        if (entity == null)
        {
            icon.SetDisplay(null, new IconDisplayData(emptyTooltip));
            return;
        }

        var definition = entity.ItemDefinition;
        icon.SetDisplay(ItemIconResolver.Item(definition), ItemDisplayFormatter.Create(entity), ItemCellAppearance.For(entity));
    }

    internal void ApplyDefinition(ClickableIcon icon, string? definitionId, long? quantity, string label,
        bool available, bool showPlaceholder, bool toolActive)
    {
        if (definitionId == null)
            icon.SetDisplay(showPlaceholder ? ItemIconResolver.Placeholder() : null, new IconDisplayData(label));
        else
        {
            var definition = GameplayDefinitions.Current.Items.GetById(definitionId);
            icon.SetDisplay(ItemIconResolver.Item(definition, toolActive),
                ItemDisplayFormatter.Create(definition.Id, quantity));
        }
        icon.DisplayModulate = toolActive ? new Color(.35f, 1f, .72f) :
            available ? Colors.White : new Color(0.6f, 0.6f, 0.6f);
        icon.Modulate = icon.DisplayModulate;
    }
}
