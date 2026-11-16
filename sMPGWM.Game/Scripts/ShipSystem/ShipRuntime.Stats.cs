using System;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime
{
    public StatBreakdown ExplainStat(ShipStat stat) => _stats.Explain(stat);

    public bool SetStatModifiers(StatContributionSource source, ReadOnlySpan<StatModifier> modifiers)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (source.Kind == StatContributionKind.Effect)
            throw new ArgumentException("Effect modifiers are managed by the ability lifecycle.", nameof(source));
        var proposed = _stats.PreviewSource(source, modifiers);
        ValidateShieldRate(proposed.ShieldCapacity, proposed);
        var revision = checked(Revision + 1);
        _ = checked(ConfigurationRevision + 1);
        var previous = Stats;
        var movementAvailable = MovementAvailable;
        if (!_stats.SetSource(source, modifiers)) return false;
        ApplyStatConsequences(previous, movementAvailable);
        Revision = revision;
        PublishChanges();
        return true;
    }

    public bool RemoveStatModifiers(StatContributionSource source) => SetStatModifiers(source, ReadOnlySpan<StatModifier>.Empty);

    private void ApplyStatConsequences(ResolvedShipStats previous, bool movementAvailable)
    {
        var current = Stats;
        _shield.SetCapacity(current.ShieldCapacity);
        _energy.SetCapacity(current.EnergyStorage);
        RefreshPower();
        if (previous.Speed != current.Speed || previous.AfterBurnerSpeed != current.AfterBurnerSpeed ||
            previous.RotationSpeed != current.RotationSpeed || previous.Acceleration != current.Acceleration ||
            previous.AfterBurnerAcceleration != current.AfterBurnerAcceleration || previous.Mass != current.Mass ||
            previous.HasEngine != current.HasEngine || movementAvailable != MovementAvailable)
            ConfigurationRevision = checked(ConfigurationRevision + 1);
    }
}
