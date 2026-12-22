using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UtilitySystem;

namespace sMPGWM.Scripts.WorldSystem;

/// <summary>World-owned stacks; drop records contain identity and motion, never a second quantity.</summary>
public sealed class WorldLootStore(ItemStore store) : IDisposable
{
    public const int MaxDrops = 16384;
    private readonly List<WorldLootDrop> _drops = new();
    private readonly Dictionary<long, WorldLootDrop> _byId = new();
    private readonly HashSet<long> _changedItems = new();
    private readonly HashSet<ulong> _incomingIdentities = new();
    public IReadOnlyList<WorldLootDrop> Drops => _drops;
    public long Revision { get; private set; }

    public bool Spawn(string definitionId, int quantity, Vector2 position, Vector2 drift)
    {
        if (quantity <= 0 || !position.IsFinite() || !drift.IsFinite() ||
            !GameplayDefinitions.Current.Items.TryGetById(definitionId, out var definition) || definition is not ResourceItemDefinition) return false;
        var count = (quantity - 1) / definition.StackLimit + 1;
        if (count > MaxDrops - _drops.Count) return false;
        _drops.EnsureCapacity(_drops.Count + count);
        _byId.EnsureCapacity(_drops.Count + count);
        var prepared = new WorldLootDrop[count];
        var made = 0;
        try
        {
            for (; made < count; made++)
            {
                var container = store.CreateContainer(1);
                prepared[made] = new WorldLootDrop((long)RuntimeIds.Next(), container, position, drift);
                var amount = Math.Min(quantity, definition.StackLimit);
                if (store.CreateItems(container, definitionId, amount) != InventoryResult.Success) return false;
                quantity -= amount;
            }
            _drops.AddRange(prepared);
            foreach (var drop in prepared) _byId.Add(drop.Id, drop);
            Revision++;
            return true;
        }
        finally
        {
            if (made != count)
                foreach (var drop in prepared)
                    if (drop != null) store.DestroyContainer(drop.Container);
        }
    }

    public int Collect(long id, ItemContainer destination)
    {
        if (!_byId.TryGetValue(id, out var drop)) return 0;
        var revision = drop.Container.Revision;
        try { return store.CollectItem(drop.ItemId, destination); }
        finally
        {
            // Publication can fail after the inventory transaction has committed.
            if (drop.Container.Revision != revision)
            {
                if (drop.Container.Slots[0] == null)
                {
                    store.DestroyContainer(drop.Container);
                    RemoveAt(_drops.IndexOf(drop));
                }
                else drop.Revision++;
                Revision++;
            }
        }
    }

    private void RemoveAt(int index)
    {
        _byId.Remove(_drops[index].Id);
        _drops[index] = _drops[^1];
        _drops.RemoveAt(_drops.Count - 1);
    }

    public void Advance(double seconds)
    {
        var damping = (float)Math.Exp(-2 * seconds);
        var moved = false;
        foreach (var drop in _drops)
        {
            if (drop.Drift == Vector2.Zero) continue;
            drop.Position += drop.Drift * ((1 - damping) / 2);
            drop.Drift *= damping;
            if (drop.Drift.LengthSquared() < 0.01f) drop.Drift = Vector2.Zero;
            drop.Revision++;
            moved = true;
        }
        if (moved) Revision++;
    }

    public WorldLootSnapshot[] Capture()
    {
        var result = new WorldLootSnapshot[_drops.Count];
        for (var i = 0; i < result.Length; i++)
        {
            var drop = _drops[i];
            result[i] = drop.Capture(store);
        }
        return result;
    }

    public static void Validate(IReadOnlyList<WorldLootSnapshot> snapshots)
        => Validate(snapshots, new HashSet<ulong>());

    private static void Validate(IReadOnlyList<WorldLootSnapshot> snapshots, HashSet<ulong> identities)
    {
        if (snapshots.Count > MaxDrops) throw new ArgumentException("Too many loot drops.");
        foreach (var row in snapshots)
        {
            if (row.Items == null || row.Id <= 0 || row.Id >= long.MaxValue || !identities.Add((ulong)row.Id) || row.Revision < 1 ||
                !row.Position.IsFinite() || !row.Drift.IsFinite() || row.Items.Slots.Count != 1 || row.Items.GrowthChunk != 0 ||
                row.Items.Id.Value == 0 || row.Items.Id.Value >= long.MaxValue || !identities.Add(row.Items.Id.Value) || row.Items.Revision < 1 ||
                row.Items.Slots[0] is not { } item || item.Id.Value == 0 || item.Id.Value >= long.MaxValue || !identities.Add(item.Id.Value) ||
                item.ItemDefinition is not ResourceItemDefinition || item.Count <= 0 || item.Count > item.ItemDefinition.StackLimit)
                throw new ArgumentException("Invalid loot snapshot.");
        }
    }

    internal bool HasRevision(long id, long revision) => _byId.TryGetValue(id, out var drop) && drop.Revision >= revision;

    public bool ApplySnapshot(IReadOnlyList<WorldLootSnapshot> snapshots) => ReplaceItems(snapshots, true);

    private bool ReplaceItems(IReadOnlyList<WorldLootSnapshot> snapshots, bool baseline)
    {
        var previous = new List<ItemContainer>(baseline ? _drops.Count : _changedItems.Count);
        _incomingIdentities.Clear();
        foreach (var drop in _drops)
        {
            if (baseline || _changedItems.Contains(drop.Id))
            {
                previous.Add(drop.Container);
                continue;
            }
            _incomingIdentities.Add((ulong)drop.Id);
            _incomingIdentities.Add(drop.StorageIdentity.Value);
            _incomingIdentities.Add(drop.ItemId.Value);
        }
        var count = _drops.Count - previous.Count + snapshots.Count;
        if (count > MaxDrops) return false;
        try { Validate(snapshots, _incomingIdentities); }
        catch (ArgumentException) { return false; }
        var states = new ItemContainerState[snapshots.Count];
        ulong maximum = 0;
        foreach (var row in snapshots) maximum = Math.Max(maximum, Math.Max((ulong)row.Id, Math.Max(row.Items.Id.Value, row.Items.Slots[0]!.Id.Value)));
        RuntimeIds.ReserveThrough(maximum);
        for (var i = 0; i < states.Length; i++)
        {
            var row = snapshots[i];
            ItemContainerId localId;
            if (_byId.TryGetValue(row.Id, out var old))
            {
                if (old.StorageIdentity != row.Items.Id || row.Revision < old.Revision) return false;
                localId = old.Container.Id;
            }
            else localId = new ItemContainerId(RuntimeIds.Next());
            states[i] = new ItemContainerState(localId, row.Items.Revision, 0, row.Items.Slots);
        }
        _drops.EnsureCapacity(count);
        _byId.EnsureCapacity(count);
        ItemContainer[] containers;
        try { containers = store.ReplaceWorldContainers(previous, states); }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        for (var i = _drops.Count - 1; i >= 0; i--)
            if (baseline || _changedItems.Contains(_drops[i].Id)) RemoveAt(i);
        for (var i = 0; i < snapshots.Count; i++)
        {
            var row = snapshots[i];
            var drop = new WorldLootDrop(row.Id, containers[i], row.Position, row.Drift, row.Revision) { StorageIdentity = row.Items.Id };
            _drops.Add(drop);
            _byId.Add(drop.Id, drop);
        }
        Revision++;
        return true;
    }

    internal bool ApplyChanges(IReadOnlyList<WorldLootSnapshot> upserts, ReadOnlySpan<long> removed, ReadOnlySpan<WorldLootMotion> motion)
    {
        _changedItems.Clear();
        foreach (var id in removed) _changedItems.Add(id);
        for (var i = 0; i < upserts.Count; i++) _changedItems.Add(upserts[i].Id);
        foreach (var row in motion)
            if (_changedItems.Contains(row.Id) || !_byId.TryGetValue(row.Id, out var current) || row.Revision <= current.Revision ||
                row.ContainerRevision != current.Container.Revision || !row.Position.IsFinite() || !row.Drift.IsFinite()) return false;
        if (_changedItems.Count != 0)
        {
            if (!ReplaceItems(upserts, false)) return false;
        }
        else if (!motion.IsEmpty) Revision++;
        foreach (var row in motion)
        {
            var drop = _byId[row.Id];
            drop.Position = row.Position;
            drop.Drift = row.Drift;
            drop.Revision = row.Revision;
        }
        return true;
    }

    public void Restore(IReadOnlyList<WorldLootSnapshot> snapshots)
    {
        Validate(snapshots);
        if (_drops.Count != 0) throw new InvalidOperationException("Restore requires empty loot storage.");
        var batch = new ItemContainerRestoration[snapshots.Count];
        var prepared = new WorldLootDrop[snapshots.Count];
        ulong maximum = 0;
        foreach (var row in snapshots)
            maximum = Math.Max(maximum, Math.Max((ulong)row.Id, Math.Max(row.Items.Id.Value, row.Items.Slots[0]!.Id.Value)));
        RuntimeIds.ReserveThrough(maximum);
        _drops.EnsureCapacity(snapshots.Count);
        _byId.EnsureCapacity(snapshots.Count);
        try
        {
            for (var i = 0; i < snapshots.Count; i++)
            {
                var row = snapshots[i];
                var container = store.CreateContainer(1);
                prepared[i] = new(row.Id, container, row.Position, row.Drift, row.Revision) { StorageIdentity = row.Items.Id };
                batch[i] = new(container, row.Items);
            }
            store.Restore(batch);
            _drops.AddRange(prepared);
            foreach (var drop in prepared) _byId.Add(drop.Id, drop);
            Revision++;
        }
        catch
        {
            foreach (var drop in prepared) if (drop != null) store.DestroyContainer(drop.Container);
            throw;
        }
    }

    public void Dispose()
    {
        foreach (var drop in _drops) store.DestroyContainer(drop.Container);
        _drops.Clear();
        _byId.Clear();
        Revision++;
    }
}
