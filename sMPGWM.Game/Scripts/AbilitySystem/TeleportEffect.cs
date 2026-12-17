namespace sMPGWM.Scripts.AbilitySystem;

public sealed record TeleportEffect(string Id, string DisplayName, string Description, double Range)
    : EffectDefinition(Id, DisplayName, Description);
