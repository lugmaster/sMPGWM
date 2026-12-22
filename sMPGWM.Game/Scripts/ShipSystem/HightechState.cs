using System;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.ShipSystem;

public readonly record struct HightechState(long CloakStartTick, double CloakEnergyConsumption, ShieldBlockEffect? Block)
{
    public bool MiningActive { get; init; }
    public bool RepairActive { get; init; }
    public bool IsCloaked => CloakEnergyConsumption > 0;
    public bool IsBlocking => Block != null;

    internal double Demand(in ResolvedShipStats stats, bool afterburner, double tools)
    {
        var demand = stats.GetEnergyConsumption(afterburner) + tools + CloakEnergyConsumption;
        // A held block diverts spare reactor output and drains the battery even on a lightly equipped ship.
        return Block != null ? Math.Max(demand, stats.EnergyProduction) + Block.EnergyPerSec : demand;
    }

    internal bool IsValid(long tick, bool dead, double energy, double shield, long shieldDeadline, double toolDemand, bool afterburnerActive) =>
        double.IsFinite(CloakEnergyConsumption) && CloakEnergyConsumption >= 0 &&
        (IsCloaked
            ? !dead && CloakStartTick >= 0 && CloakStartTick <= tick && energy > 0 && shield == 0 &&
                shieldDeadline == 0 && toolDemand == 0 && !MiningActive && !RepairActive && !afterburnerActive
            : CloakStartTick == 0) &&
        (Block == null || Block.IsValid && !dead && !IsCloaked && energy > 0 && shield > 0 && tick >= shieldDeadline) &&
        (!dead || !MiningActive && !RepairActive);
}
