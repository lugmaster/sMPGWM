using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Scripts.ItemSystem;

public abstract record ToolItemDefinition(string id, string displayName, string categoryName, string description,
    bool canStack, int stackLimit, IconDefinition icon)
    : ItemDefinition(id, displayName, categoryName, description, canStack, stackLimit, icon)
{
    public IconDefinition? ActiveIcon { get; init; }
    public required ToolPresentationDefinition Presentation { get; init; }
    public required TargetCategories Targets { get; init; }
    public required double Range { get; init; }
    public required double EnergyConsumption { get; init; }
    public required double EnergyPerSec { get; init; }
    public double PulseInterval { get; init; } = 0.5;
}
