namespace sMPGWM.Scripts.AbilitySystem;

public sealed record CloakEffect(string Id, string DisplayName, string Description, double EnergyPerSec)
    : EffectDefinition(Id, DisplayName, Description);
