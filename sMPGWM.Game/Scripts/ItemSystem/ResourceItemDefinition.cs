using Godot;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.ItemSystem;

public sealed record ResourceItemDefinition(string id, string displayName, string categoryName, string description,
    bool canStack, int stackLimit, IconDefinition icon)
    : ItemDefinition(id, displayName, categoryName, description, canStack, stackLimit, icon)
{
    public required long BaseValue { get; init; }
    public string DropSprite { get; init; } = "crate";
    public Color DropColor { get; init; } = Colors.White;
}
