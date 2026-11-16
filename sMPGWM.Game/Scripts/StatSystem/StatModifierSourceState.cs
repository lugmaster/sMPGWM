using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.StatSystem;

public sealed class StatModifierSourceState
{
    private readonly StatModifier[] _modifiers;
    public StatContributionSource Source { get; }
    public IReadOnlyList<StatModifier> Modifiers { get; }
    internal ReadOnlySpan<StatModifier> Values => _modifiers;

    public StatModifierSourceState(StatContributionSource source, ReadOnlySpan<StatModifier> modifiers)
    {
        Source = source;
        _modifiers = modifiers.ToArray();
        Modifiers = Array.AsReadOnly(_modifiers);
    }
}
