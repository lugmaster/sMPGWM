using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.AbilitySystem;
public sealed class EffectProcessingSystem
{
    internal static void ResolvePresence(StatsController stats, bool present) => stats.SetEffectsEnabled(present);
}
