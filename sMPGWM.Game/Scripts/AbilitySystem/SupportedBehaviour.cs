using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.AbilitySystem;

internal sealed record SupportedBehaviour(BehaviourDefinition Definition, long DurationTicks)
{
    internal StatModifier? Periodic { get; init; }
    internal long Interval { get; init; }
    internal long FadeTicks { get; init; }
    internal StatModifier[] Modifiers { get; init; } = [];
    internal bool HasModifierLimits { get; init; }
    internal bool HasSharedLimits => HasModifierLimits || Periodic != null;
    internal int DisabledMask { get; } = Mask(Definition);

    private static int Mask(BehaviourDefinition definition)
    {
        var mask = 0;
        for (var i = 0; i < definition.DisabledCapabilities.Count; i++)
            mask |= 1 << (int)definition.DisabledCapabilities[i];
        return mask;
    }
}
