using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.ItemSystem.Hotbar;
internal sealed class ItemHotbarState : IDisposable
{
    public const int Columns = 10;
    public const int PositionCount = Columns * 2;
    private ulong _session;
    private bool _publishing;
    private bool _disposed;
    private readonly Action<Exception>? _reportError;
    public IReadOnlyList<HotbarBinding?> Entries { get; private set; }
    public long Revision { get; private set; }
    public event Action? Changed;

    public ItemHotbarState(Action<Exception>? reportError = null) : this(Array.Empty<HotbarBinding?>(), reportError) { }

    // TEST-SUPPORT: HOTBAR-SEED-STATE-*
    // Tests: sMPGWM.Tests.ItemSystem.ItemHotbarTests
    // Tests: sMPGWM.Tests.UiSystem.ItemInteractionControllerTests
    // Tests: sMPGWM.Tests.NetworkSystem.EquipmentConfigurationReplicationTests
    internal ItemHotbarState(IEnumerable<HotbarBinding?> initialBindings, Action<Exception>? reportError = null)
    {
        ArgumentNullException.ThrowIfNull(initialBindings);
        var entries = new HotbarBinding?[PositionCount];
        var index = 0;
        foreach (var binding in initialBindings)
        {
            if (index == PositionCount)
                throw new ArgumentException("Initial bindings must fit the hotbar.", nameof(initialBindings));
            entries[index++] = binding;
        }
        Entries = Array.AsReadOnly(entries);
        _reportError = reportError;
    }

    public void SetEditSession(ulong session) => _session = _disposed ? 0UL : session;

    internal void RestoreState(ItemHotbarSnapshot snapshot)
    {
        if (_disposed || _publishing || Revision != 0)
            throw new InvalidOperationException("Hotbar restoration requires unused state.");
        foreach (var binding in Entries)
            if (binding != null) throw new InvalidOperationException("Hotbar already contains bindings.");
        Entries = snapshot.Entries;
        Revision = snapshot.Revision;
        _session = 0;
    }

    public HotbarResult ValidateEdit(ulong session, long revision, int position)
    {
        if (_disposed) return HotbarResult.Disposed;
        if (_publishing) return HotbarResult.PublicationInProgress;
        if (_session == 0UL || session != _session) return HotbarResult.InvalidSession;
        if (revision != Revision) return HotbarResult.StaleRevision;
        return position is >= 0 and < PositionCount ? HotbarResult.Success : HotbarResult.InvalidPosition;
    }

    internal HotbarResult ValidateAssignment(ulong session, long revision, int position, HotbarBinding binding)
    {
        var result = ValidateEdit(session, revision, position);
        if (result != HotbarResult.Success) return result;
        return Entries[position] == binding ? HotbarResult.NoChange : HotbarResult.Success;
    }

    internal HotbarResult Assign(ulong session, long revision, int position, HotbarBinding binding)
    {
        var result = ValidateAssignment(session, revision, position, binding);
        if (result != HotbarResult.Success) return result;
        var next = CopyEntries();
        next[position] = binding;
        return Publish(next);
    }

    public HotbarResult ValidateMove(ulong session, long revision, int source, int destination)
    {
        var result = ValidateEdit(session, revision, source);
        if (result != HotbarResult.Success) return result;
        result = ValidateEdit(session, revision, destination);
        if (result != HotbarResult.Success) return result;
        if (source == destination || Entries[source] == null || Entries[source] == Entries[destination]) return HotbarResult.NoChange;
        return HotbarResult.Success;
    }

    public HotbarResult Move(ulong session, long revision, int source, int destination)
    {
        var result = ValidateMove(session, revision, source, destination);
        if (result != HotbarResult.Success) return result;
        var next = CopyEntries();
        (next[source], next[destination]) = (next[destination], next[source]);
        return Publish(next);
    }

    public HotbarResult Clear(ulong session, long revision, int position)
    {
        var result = ValidateEdit(session, revision, position);
        if (result != HotbarResult.Success) return result;
        if (Entries[position] == null) return HotbarResult.NoChange;
        var next = CopyEntries();
        next[position] = null;
        return Publish(next);
    }

    private HotbarBinding?[] CopyEntries()
    {
        var copy = new HotbarBinding?[PositionCount];
        for (var i = 0; i < copy.Length; i++) copy[i] = Entries[i];
        return copy;
    }

    internal bool RemoveBindings(Predicate<HotbarBinding> remove)
    {
        if (_disposed) return false;
        HotbarBinding?[]? next = null;
        for (var index = 0; index < Entries.Count; index++)
        {
            if (Entries[index] is not { } binding || !remove(binding)) continue;
            next ??= CopyEntries();
            next[index] = null;
        }
        if (next == null) return false;
        Publish(next);
        return true;
    }

    private HotbarResult Publish(HotbarBinding?[] next)
    {
        var snapshot = Array.AsReadOnly(next);
        var revision = checked(Revision + 1);
        Entries = snapshot;
        Revision = revision;
        var wasPublishing = _publishing;
        _publishing = true;
        try
        {
            if (Changed is { } handlers)
                foreach (Action observer in handlers.GetInvocationList())
                    try { observer(); }
                    catch (Exception exception)
                    {
                        // TODO: Add subscriber recovery through its owner (rebuild or disable a failed view).
                        // Preserve committed state and remaining notifications; also surface error-reporter failures.
                        try { _reportError?.Invoke(exception); }
                        catch (Exception) { }
                    }
        }
        finally { _publishing = wasPublishing; }
        return HotbarResult.Success;
    }

    public void Dispose()
    {
        _disposed = true;
        _session = 0UL;
        Changed = null;
    }
}
