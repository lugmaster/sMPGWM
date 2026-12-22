using sMPGWM.Scripts.CombatSystem;

namespace sMPGWM.Scripts.AbilitySystem;

public sealed record DealDamageEffect(string Id, string DisplayName, string Description, DamageSourceDefinition DamageSource, double Amount)
    : EffectDefinition(Id, DisplayName, Description);
