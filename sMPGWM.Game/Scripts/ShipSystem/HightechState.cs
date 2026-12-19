namespace sMPGWM.Scripts.ShipSystem;

public readonly record struct HightechState(long CloakStartTick, double CloakEnergyConsumption,
    long BlockDeadline, double BlockReduction)
{
    public bool MiningActive { get; init; }
    public bool RepairActive { get; init; }
    public bool IsCloaked => CloakEnergyConsumption > 0;

    internal bool IsValid(long tick, bool dead, double energy, double shield, long shieldDeadline, double toolDemand, bool afterburnerActive) =>
        double.IsFinite(CloakEnergyConsumption) && CloakEnergyConsumption >= 0 &&
        (IsCloaked
            ? !dead && CloakStartTick >= 0 && CloakStartTick <= tick && energy > 0 && shield == 0 &&
                shieldDeadline == 0 && toolDemand == 0 && !MiningActive && !RepairActive && !afterburnerActive
            : CloakStartTick == 0) &&
        (BlockDeadline == 0 ? BlockReduction == 0 :
            !dead && BlockDeadline > tick && BlockReduction is > 0 and <= 1) &&
        (!dead || !MiningActive && !RepairActive);
}
