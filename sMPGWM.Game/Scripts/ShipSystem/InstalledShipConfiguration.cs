using System.Collections.Generic;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.ShipSystem;

public readonly record struct InstalledShipConfiguration(
    bool HasEngine, bool HasHull, bool HasShieldGenerator, bool HasReactor, bool HasBattery,
    ulong BatteryIdentity = 0)
{
    public bool IsValid => HasBattery || BatteryIdentity == 0;

    public bool Allows(ResolvedShipStats stats) => IsValid && stats.IsValid &&
        (HasEngine || stats.Speed == 0 && stats.AfterBurnerSpeed == 0 && stats.RotationSpeed == 0 &&
            stats.Acceleration == 0 && stats.AfterBurnerAcceleration == 0 && stats.AfterBurnerEnergyConsumption == 0) &&
        (HasHull || stats.Armor == 0) &&
        (HasShieldGenerator ? stats.ShieldRegenerationPerSecond > 0 && stats.ShieldRecoveryPerSecond > 0 :
            stats.ShieldCapacity == 0 && stats.ShieldFlatModifier == 0 && stats.ShieldRegenerationPerSecond == 0 &&
            stats.ShieldRecoveryPerSecond == 0 && stats.EnergyPerShieldPoint == 0 && stats.DownTime == 0) &&
        (HasReactor || stats.EnergyProduction == 0) && (HasBattery || stats.EnergyStorage == 0);

    public static InstalledShipConfiguration FromEquipment(IReadOnlyList<ItemEntity?> slots)
    {
        var configuration = new InstalledShipConfiguration();
        for (var i = 0; i < slots.Count; i++)
        {
            if (slots[i] is not { } item) continue;
            configuration = item.ItemDefinition switch
            {
                EngineItemDefinition => configuration with { HasEngine = true },
                HullItemDefinition => configuration with { HasHull = true },
                ShieldGeneratorItemDefinition => configuration with { HasShieldGenerator = true },
                ReactorItemDefinition => configuration with { HasReactor = true },
                BatteryItemDefinition => configuration with { HasBattery = true, BatteryIdentity = item.Id.Value },
                _ => configuration
            };
        }
        return configuration;
    }
}
