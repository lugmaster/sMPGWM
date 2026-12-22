using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.ItemSystem;

public sealed record HightechItemDefinition(string id, string displayName, string categoryName, string description,
    bool canStack, int stackLimit, IconDefinition icon)
    : ItemDefinition(id, displayName, categoryName, description, canStack, stackLimit, icon)
{
    public required string Archetype { get; init; }
    public required double EnergyConsumption { get; init; }
    public double ArmorFlat { get; init; }
    public double ArmorFraction { get; init; }
    public double EnergyStorageFlat { get; init; }
    public double EnergyStorageFraction { get; init; }
    public double EnergyProductionFlat { get; init; }
    public double EnergyProductionFraction { get; init; }
    public bool HeavyWeaponUpgrade { get; init; }
}
