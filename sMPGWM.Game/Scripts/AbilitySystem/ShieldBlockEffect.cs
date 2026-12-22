namespace sMPGWM.Scripts.AbilitySystem;

public sealed record ShieldBlockEffect(string Id, string DisplayName, string Description, double EnergyPerSec,
    double Reduction, float AccelerationFactor, float RotationFactor)
    : EffectDefinition(Id, DisplayName, Description)
{
    internal bool IsValid => double.IsFinite(EnergyPerSec) && EnergyPerSec > 0 && Reduction is > 0 and <= 1 &&
        AccelerationFactor is > 0 and <= 1 && RotationFactor is > 0 and <= 1;
}
