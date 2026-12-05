using System;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed class AsteroidFieldRuntime
{
    public AsteroidFieldRecord Descriptor { get; }
    internal AsteroidInstanceRecord[] Records { get; set; }
    internal AsteroidMiningState[] Mining { get; set; }
    public AsteroidFieldArrangementBank? Bank { get; }
    public long Generation { get; internal set; } = 1;
    public long Revision { get; internal set; } = 1;
    public long Deadline { get; internal set; } = -1;
    public int Variant { get; internal set; }
    public bool Resident { get; internal set; }
    public bool Synchronized { get; internal set; } = true;
    internal long ReleaseTick = -1;
    internal int PreparedSlots;
    internal int RetirementSlot;
    internal bool Retiring;
    internal int RegenerationSlot = -1;
    internal int PendingVariant;
    internal AsteroidMiningState[] MiningBuffer;

    internal AsteroidFieldRuntime(AsteroidFieldRecord descriptor, AsteroidInstanceRecord[] records,
        AsteroidMiningState[] mining, AsteroidFieldArrangementBank? bank)
    {
        Descriptor = descriptor; Records = records; Mining = mining; Bank = bank;
        MiningBuffer = bank == null ? Array.Empty<AsteroidMiningState>() : new AsteroidMiningState[mining.Length];
        for (var i = 0; i < MiningBuffer.Length; i++) MiningBuffer[i] = new AsteroidMiningState(mining[i].Snapshot);
    }
}
