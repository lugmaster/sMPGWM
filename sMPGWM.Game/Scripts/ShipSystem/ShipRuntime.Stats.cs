using System;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime
{
    private long _statSourceRevision;
    public long StatSourceRevision => _statSourceRevision + ShipEffectState.Revision;

    public double MiningEfficiency(double upgradedPercent) =>
        Math.Clamp(_stats.ResolveWeaponValue(ShipStat.MiningEfficiency, upgradedPercent / 100) * 100, 0, 100);

    public StatBreakdown ExplainStat(ShipStat stat) => _stats.Explain(stat);

    public bool SetStatModifiers(StatContributionSource source, ReadOnlySpan<StatModifier> modifiers)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (source.Kind == StatContributionKind.Effect)
            throw new ArgumentException("Effect modifiers are managed by the ability lifecycle.", nameof(source));
        ValidateReloadCancellation();
        var revision = checked(Revision + 1);
        _ = checked(ConfigurationRevision + 1);
        var previous = ResolvedShipStats;
        var movementAvailable = MovementAvailable;
        if (!_stats.SetSource(source, modifiers)) return false;
        _statSourceRevision++;
        ApplyStatConsequences(previous, movementAvailable);
        Revision = revision;
        PublishChanges();
        return true;
    }

    public bool RemoveStatModifiers(StatContributionSource source) => SetStatModifiers(source, ReadOnlySpan<StatModifier>.Empty);

    private void ApplyStatConsequences(ResolvedShipStats previous, bool movementAvailable)
    {
        var current = ResolvedShipStats;
        ClampResources();
        RefreshPower();
        if (previous.Speed != current.Speed || previous.AfterBurnerSpeed != current.AfterBurnerSpeed ||
            previous.RotationSpeed != current.RotationSpeed || previous.Acceleration != current.Acceleration ||
            previous.AfterBurnerAcceleration != current.AfterBurnerAcceleration || previous.Mass != current.Mass ||
            movementAvailable != MovementAvailable)
            ConfigurationRevision = checked(ConfigurationRevision + 1);
    }

    private void ClampResources()
    {
        _healthSystem.Reconcile(ResolvedShipStats.HealthCapacity);
        _shieldSystem.Reconcile(ResolvedShipStats.ShieldCapacity);
        _energySystem.Reconcile(ResolvedShipStats.EnergyStorage, _energySystem.BatteryIdentity);
    }
}
