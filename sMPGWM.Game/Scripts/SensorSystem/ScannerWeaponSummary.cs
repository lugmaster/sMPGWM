namespace sMPGWM.Scripts.SensorSystem;

public readonly record struct ScannerWeaponSummary(int Slot, byte Groups, string DefinitionId,
    double SustainedDps, string DamageSource)
{
    public const int BuiltInSlot = -1;
}
