using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.ItemSystem;

public abstract record IngredientItemDefinition(string id, string displayName, string categoryName, string description,
    bool canStack, int stackLimit, IconDefinition icon)
    : ItemDefinition(id, displayName, categoryName, description, canStack, stackLimit, icon)
{
    public required long BaseValue { get; init; }
    public Color DropColor { get; init; } = Colors.White;
    public required IReadOnlyList<string> OfferedModifierIds { get; init; }
}
