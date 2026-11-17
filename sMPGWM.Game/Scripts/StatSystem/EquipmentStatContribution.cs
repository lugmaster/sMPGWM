namespace sMPGWM.Scripts.StatSystem;

public readonly record struct EquipmentStatContribution(ulong ItemIdentity, string DefinitionId,
    ShipStat Stat, double Value);
