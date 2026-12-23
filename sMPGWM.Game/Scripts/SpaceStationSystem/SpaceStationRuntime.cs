using System;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.SpaceStationSystem;

public sealed class SpaceStationRuntime
{
    private readonly EnergySystem.EnergySystem _energy = new();
    private readonly ShieldSystem.ShieldSystem _shield = new();
    private readonly ResolvedShipStats _stats;
    private long _tick;
    public SpaceStationDefinition Definition { get; }
    public double Health { get; private set; }
    public double Shield => _shield.Current;
    public double Energy => _energy.Current;
    public double? ShieldRecoveryRestored => _shield.RecoveryRestored;
    public double ShieldDowntimeRemaining => Math.Max(0, _shield.DowntimeDeadline - _tick) * SimulationTiming.DeltaSeconds;
    public bool ShieldProtectionAvailable => ShieldSystem.ShieldSystem.ProtectionAvailable(
        _stats.ShieldCapacity > 0, !Destroyed && Energy > 0, Shield, _tick, _shield.DowntimeDeadline);
    public double LastRefreshTime { get; private set; }
    public bool Destroyed => Health <= 0;
    public event Action<double>? Refreshed;

    public SpaceStationRuntime(SpaceStationDefinition definition, double simulationTime)
    {
        ArgumentNullException.ThrowIfNull(definition);
        Definition = definition;
        _tick = TickAt(simulationTime);
        Health = definition.Health;
        _stats = new ResolvedShipStats
        {
            EnergyProduction = definition.EnergyRegenerationPerSecond, EnergyStorage = definition.EnergyStorage,
            ShieldCapacity = definition.ShieldCapacity, DownTime = definition.DownTime,
            ShieldRegenerationPerSecond = definition.ShieldRegenerationPerSecond,
            ShieldRecoveryPerSecond = definition.ShieldRecoveryPerSecond, EnergyPerShieldPoint = definition.EnergyPerShieldPoint
        };
        _shield.Install(definition.ShieldCapacity, 0);
        _energy.Install(definition.EnergyStorage, 0, false);
        LastRefreshTime = simulationTime;
    }

    public bool TrySpendEnergy(double cost)
    {
        if (Destroyed || Energy == 0 || !_energy.CanSpend(cost)) return false;
        _energy.Spend(cost);
        return true;
    }

    public void Refresh(double simulationTime)
    {
        var tick = TickAt(simulationTime);
        if (simulationTime < LastRefreshTime) throw new ArgumentOutOfRangeException(nameof(simulationTime));
        var elapsed = simulationTime - LastRefreshTime;
        LastRefreshTime = simulationTime;
        if (elapsed == 0 || Destroyed) return;
        Health += Math.Min(Definition.Health - Health, Definition.HealthRegeneration * elapsed);
        AdvanceResources(tick);
        Refreshed?.Invoke(elapsed);
    }

    private void AdvanceResources(long tick)
    {
        var emptyTick = -1L;
        var emptyShield = -1d;
        while (_tick < tick)
        {
            // Inactive stations can catch up in one pass when production covers the entire shield draw.
            var until = tick;
            if (Energy == 0)
            {
                // A deficit can alternate charging and draining forever. Skip only exact repeats outside recovery.
                if (Shield > 0 && _tick >= _shield.DowntimeDeadline && ShieldRecoveryRestored == null)
                {
                    if (Shield == emptyShield)
                    {
                        var period = _tick - emptyTick;
                        _tick = tick - (tick - _tick) % period;
                        if (_tick == tick) return;
                    }
                    emptyTick = _tick;
                    emptyShield = Shield;
                }
                if (Shield > 0 || _stats.EnergyProduction > 0 && _stats.EnergyStorage > 0)
                    until = _tick + 1;
            }
            else if (Shield < _stats.ShieldCapacity && !_shield.WaitingForSurplus(_stats.EnergyProduction, 0))
            {
                if (_tick + 1 < _shield.DowntimeDeadline) until = Math.Min(tick, _shield.DowntimeDeadline - 1);
                else if (_stats.EnergyProduction < _stats.ShieldRegenerationPerSecond * _stats.EnergyPerShieldPoint)
                    until = _tick + 1;
            }
            var elapsed = (until - _tick) * SimulationTiming.DeltaSeconds;
            _tick = until;
            _shield.Advance(_stats, _energy, 0, Energy > 0, _tick, elapsed);
            if (Energy == 0) _shield.Drain(_stats, true, _tick);
        }
    }

    public DamageResult Damage(double amount, double simulationTime) =>
        Damage(DamageRequest.Neutral(amount), simulationTime);

    public DamageResult Damage(DamageRequest request, double simulationTime)
    {
        if (!request.IsValid) throw new ArgumentOutOfRangeException(nameof(request));
        Refresh(simulationTime);
        if (Destroyed || request.Damage == 0) return default;
        var healthBefore = Health;
        var (absorbed, remaining) = request.SplitShield(ShieldProtectionAvailable ? Shield : 0);
        if (absorbed > 0) _shield.Change(Shield - absorbed, _stats, true, _tick);
        Health = Math.Max(0, Health - remaining * request.HullDamageMultiplier);
        return new DamageResult(absorbed, healthBefore - Health, absorbed > 0, Destroyed);
    }

    internal void Restore(double health, double shield, double energy, double downtime, double lastRefreshTime, double? recoveryRestored)
    {
        var tick = TickAt(lastRefreshTime);
        if (!double.IsFinite(health) || health < 0 || health > Definition.Health ||
            !ShieldSystem.ShieldSystem.IsValid(shield, Definition.ShieldCapacity, 0, recoveryRestored) ||
            !EnergySystem.EnergySystem.IsValid(energy, Definition.EnergyStorage) ||
            !double.IsFinite(downtime) || downtime < 0 ||
            downtime > SimulationTiming.MillisecondsToTicks(Definition.DownTime) * SimulationTiming.DeltaSeconds)
            throw new ArgumentException("Invalid station resource state.");
        var remaining = (long)Math.Round(downtime * SimulationTiming.StepsPerSecond);
        _shield.Install(shield, checked(tick + remaining), recoveryRestored);
        _tick = tick;
        Health = health;
        _energy.Install(energy, 0, false);
        LastRefreshTime = lastRefreshTime;
    }

    internal static bool IsValidTime(double time, double downTime) => double.IsFinite(time) && time >= 0 &&
        time * SimulationTiming.StepsPerSecond < long.MaxValue - SimulationTiming.MillisecondsToTicks(downTime);

    private long TickAt(double time)
    {
        if (!IsValidTime(time, Definition.DownTime)) throw new ArgumentOutOfRangeException(nameof(time));
        return (long)Math.Round(time * SimulationTiming.StepsPerSecond);
    }
}
