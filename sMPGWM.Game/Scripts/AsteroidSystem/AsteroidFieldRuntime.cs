using System;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed class AsteroidFieldRuntime
{
    private AsteroidGenerationState _active;
    private AsteroidGenerationState? _replacement;
    public AsteroidFieldRecord Descriptor { get; }
    internal AsteroidInstanceRecord[] Records => _active.Records;
    internal AsteroidMiningState[] Mining => _active.Mining;
    public AsteroidFieldArrangementBank? Bank { get; }
    public long Generation { get => _active.Generation; internal set => _active.Generation = value; }
    public long Revision { get => _active.Revision; internal set => _active.Revision = value; }
    public long Deadline { get => _active.Deadline; internal set => _active.Deadline = value; }
    public int Variant { get => _active.Variant; internal set => _active.Variant = value; }
    public AsteroidNativeState NativeState { get; private set; }
    public bool Resident => NativeState == AsteroidNativeState.Resident;
    internal bool Retiring => NativeState == AsteroidNativeState.Retiring;
    public bool Synchronized { get; internal set; } = true;
    internal bool LogicalInstalled = true;
    internal long NativeLease { get; private set; }
    internal long ReleaseTick = -1;
    internal int PreparedSlots;
    internal int RetirementSlot;
    internal int RegenerationSlot { get; private set; } = -1;
    internal int PendingVariant => PendingGeneration.Variant;
    internal AsteroidGenerationState PendingGeneration => RegenerationSlot >= 0 ? _replacement! :
        throw new InvalidOperationException("No pending asteroid generation.");

    internal AsteroidFieldRuntime(AsteroidFieldRecord descriptor, AsteroidInstanceRecord[] records,
        AsteroidMiningState[] mining, AsteroidFieldArrangementBank? bank)
    {
        Descriptor = descriptor;
        Bank = bank;
        _active = new AsteroidGenerationState(records, mining);
        if (bank == null) return;
        var buffer = new AsteroidMiningState[mining.Length];
        for (var i = 0; i < buffer.Length; i++) buffer[i] = new AsteroidMiningState(mining[i].Snapshot);
        _replacement = new AsteroidGenerationState(records, buffer);
    }

    internal void BeginReplacement()
    {
        if (RegenerationSlot >= 0) throw new InvalidOperationException("Replacement is already pending.");
        if (Bank == null || _replacement == null) throw new InvalidOperationException("Field has no arrangement bank.");
        _replacement.Generation = checked(Generation + 1);
        _replacement.Variant = Bank.NextVariant(Variant);
        _replacement.Records = Bank.GetRecords(_replacement.Variant);
        _replacement.Revision = checked(Revision + 1);
        _replacement.Deadline = -1;
        RegenerationSlot = 0;
    }

    internal void AdvanceReplacement() => RegenerationSlot++;

    internal void CommitReplacement()
    {
        if (RegenerationSlot != PendingGeneration.Records.Length)
            throw new InvalidOperationException("Asteroid replacement is incomplete.");
        (_active, _replacement) = (_replacement!, _active);
        RegenerationSlot = -1;
    }

    internal void BeginPreparation(long lease)
    {
        if (NativeState != AsteroidNativeState.Dormant) throw new InvalidOperationException("Field is not dormant.");
        NativeLease = lease;
        PreparedSlots = 0;
        NativeState = AsteroidNativeState.Preparing;
    }

    internal void CompletePreparation()
    {
        if (NativeState != AsteroidNativeState.Preparing || PreparedSlots != Records.Length)
            throw new InvalidOperationException("Field native preparation is incomplete.");
        PreparedSlots = 0;
        NativeState = AsteroidNativeState.Resident;
    }

    internal void BeginRetirement()
    {
        if (Retiring) return;
        PreparedSlots = 0;
        RetirementSlot = 0;
        ReleaseTick = -1;
        NativeState = AsteroidNativeState.Retiring;
    }

    internal void CompleteRetirement()
    {
        if (!Retiring) throw new InvalidOperationException("Field is not retiring.");
        NativeState = AsteroidNativeState.Dormant;
    }
}
