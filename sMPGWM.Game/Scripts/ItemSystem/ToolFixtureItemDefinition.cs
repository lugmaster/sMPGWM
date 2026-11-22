using System;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.ItemSystem;

public sealed record ToolFixtureItemDefinition(string id, string displayName, string categoryName, string description,
    bool canStack, int stackLimit, IconDefinition icon)
    : ItemDefinition(id, displayName, categoryName, description, canStack, stackLimit, icon)
{
    private readonly int _toolSlots;
    public required int ToolSlots
    {
        get => _toolSlots;
        init
        {
            if (value is < 0 or > 9) throw new ArgumentOutOfRangeException(nameof(ToolSlots));
            _toolSlots = value;
        }
    }
}
