using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.ItemSystem;

public sealed record MiningLaserItemDefinition(string id, string displayName, string categoryName, string description,
    bool canStack, int stackLimit, IconDefinition icon)
    : ToolItemDefinition(id, displayName, categoryName, description, canStack, stackLimit, icon)
{
    public required double Impact { get; init; }
    public required double EfficiencyPercent { get; init; }
}
