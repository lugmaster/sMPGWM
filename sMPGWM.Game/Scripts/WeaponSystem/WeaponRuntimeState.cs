using sMPGWM.Scripts.GamePlaySystem;
using System;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Scripts.WeaponSystem;

public sealed class WeaponRuntimeState
{
    private readonly WeaponCadence _cadence = new();
    private long _completedReloadDuration;
    public long Revision { get; private set; } = 1;
    public double NextEligibleTick => _cadence.NextEligibleTick;
    public long Sequence => _cadence.Sequence;
    public long LastAcceptedTick => _cadence.LastAcceptedTick;
    public int Rounds { get; private set; }
    public int Capacity { get; }
    public long ReloadDurationTicks { get; }
    public long ReloadStartTick { get; private set; } = -1;
    public long ReloadDeadlineTick { get; private set; } = -1;
    public long ActiveReloadDurationTicks => IsReloading ? ReloadDeadlineTick - ReloadStartTick : 0;
    public bool IsReloading => ReloadStartTick >= 0;

    public WeaponRuntimeState(WeaponSupplyDefinition supply)
    {
        ArgumentNullException.ThrowIfNull(supply);
        if (supply is not AmmunitionSupplyDefinition ammunition) return;
        Capacity = ammunition.AmmoCapacity;
        Rounds = Capacity;
        var duration = (double)SimulationTiming.MillisecondsToTicks(ammunition.ReloadDurationMs);
        if (!double.IsFinite(duration) || duration > SnapshotEnvelope.MaxTick)
            throw new ArgumentOutOfRangeException(nameof(supply));
        ReloadDurationTicks = Math.Max(1, (long)duration);
    }

    internal WeaponRuntimeState(int capacity, long reloadDurationTicks)
    {
        Capacity = Rounds = capacity;
        ReloadDurationTicks = reloadDurationTicks;
    }

    public bool CanAccept(long tick, double attacksPerSecond) => tick >= 0 &&
        double.IsFinite(attacksPerSecond) && attacksPerSecond > 0 && attacksPerSecond <= SimulationTiming.StepsPerSecond &&
        !IsReloading && (Capacity == 0 || Rounds > 0) && tick > LastAcceptedTick && tick + 1e-9 >= NextEligibleTick;

    public void ValidateAcceptance(long tick, double attacksPerSecond, long? reloadDurationTicks = null)
    {
        var duration = ResolveReloadDuration(reloadDurationTicks);
        if (!CanAccept(tick, attacksPerSecond)) throw new InvalidOperationException("Weapon cannot accept this shot.");
        if (tick > SnapshotEnvelope.MaxTick - SimulationTiming.StepsPerSecond / attacksPerSecond || Sequence >= long.MaxValue - 1 || Revision >= long.MaxValue - 1 ||
            Capacity > 0 && Rounds == 1 && tick > SnapshotEnvelope.MaxTick - duration)
            throw new OverflowException("Weapon state exceeds its supported domain.");
    }

    public bool TryAccept(long tick, double attacksPerSecond, bool eligible, long? reloadDurationTicks = null)
    {
        var duration = ResolveReloadDuration(reloadDurationTicks);
        var ready = !IsReloading && (Capacity == 0 || Rounds > 0);
        if (eligible && ready && CanAccept(tick, attacksPerSecond)) ValidateAcceptance(tick, attacksPerSecond, duration);
        // Keep requested-fire continuity through short reloads; long reloads start a new phase.
        if (!_cadence.TryAccept(tick, attacksPerSecond, eligible, ready,
                attacksPerSecond > 0 && _completedReloadDuration > SimulationTiming.StepsPerSecond / attacksPerSecond)) return false;
        _completedReloadDuration = 0;
        if (Capacity > 0 && --Rounds == 0)
        {
            ReloadStartTick = tick;
            ReloadDeadlineTick = tick + duration;
        }
        Revision++;
        return true;
    }

    public bool TryStartReload(long tick, long? reloadDurationTicks = null)
    {
        if (Capacity == 0 || Rounds == Capacity || IsReloading) return false;
        var duration = ResolveReloadDuration(reloadDurationTicks);
        if (tick < 0 || tick > SnapshotEnvelope.MaxTick - duration) throw new ArgumentOutOfRangeException(nameof(tick));
        var revision = checked(Revision + 1);
        if (revision == long.MaxValue) throw new OverflowException();
        ReloadStartTick = tick;
        ReloadDeadlineTick = tick + duration;
        Revision = revision;
        return true;
    }

    public bool CancelReload()
    {
        if (!IsReloading) return false;
        var revision = checked(Revision + 1);
        if (revision == long.MaxValue) throw new OverflowException();
        ReloadStartTick = ReloadDeadlineTick = -1;
        Revision = revision;
        return true;
    }

    public bool CompleteReload(long tick)
    {
        if (!IsReloading || tick < ReloadDeadlineTick) return false;
        var duration = ActiveReloadDurationTicks;
        CancelReload();
        _completedReloadDuration = duration;
        Rounds = Capacity;
        return true;
    }

    public void Restore(long revision, double next, long sequence, long last, int rounds, long start, long deadline)
    {
        if (revision < 1 || revision == long.MaxValue || revision <= sequence || rounds < 0 || rounds > Capacity ||
            (start == -1 ? deadline != -1 : Capacity == 0 || rounds == Capacity || start < 0 ||
                start < last || start >= SnapshotEnvelope.MaxTick || deadline <= start || deadline > SnapshotEnvelope.MaxTick))
            throw new ArgumentException("Invalid weapon supply state.");
        _cadence.Restore(next, sequence, last);
        Revision = revision;
        Rounds = rounds;
        ReloadStartTick = start;
        ReloadDeadlineTick = deadline;
        _completedReloadDuration = 0;
    }

    private long ResolveReloadDuration(long? effective)
    {
        if (Capacity == 0) return 0;
        var duration = effective ?? ReloadDurationTicks;
        if (duration < 1 || duration > SnapshotEnvelope.MaxTick) throw new ArgumentOutOfRangeException(nameof(effective));
        return duration;
    }

    public bool SameAs(WeaponRuntimeState other) => Revision == other.Revision && NextEligibleTick == other.NextEligibleTick &&
        Sequence == other.Sequence && LastAcceptedTick == other.LastAcceptedTick && Rounds == other.Rounds &&
        ReloadStartTick == other.ReloadStartTick && ReloadDeadlineTick == other.ReloadDeadlineTick;

    internal void ResetForRespawn()
    {
        var revision = checked(Revision + 1);
        // Shot identities must remain unique for network and presentation deduplication.
        _cadence.ResetCooldown();
        _completedReloadDuration = 0;
        Rounds = Capacity;
        ReloadStartTick = ReloadDeadlineTick = -1;
        Revision = revision;
    }

    public WeaponRuntimeState Capture()
    {
        var copy = new WeaponRuntimeState(Capacity, ReloadDurationTicks);
        copy.Restore(Revision, NextEligibleTick, Sequence, LastAcceptedTick, Rounds, ReloadStartTick, ReloadDeadlineTick);
        copy._completedReloadDuration = _completedReloadDuration;
        return copy;
    }
}
