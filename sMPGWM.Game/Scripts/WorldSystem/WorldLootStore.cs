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
                    var index = _drops.IndexOf(drop);
                    _drops[index] = _drops[^1];
                    _drops.RemoveAt(_drops.Count - 1);
                    _byId.Remove(id);
                }
                else drop.Revision++;
                Revision++;
            }
        }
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
    {
        if (snapshots.Count > MaxDrops) throw new ArgumentException("Too many loot drops.");
        var identities = new HashSet<ulong>();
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

    public bool ApplySnapshot(IReadOnlyList<WorldLootSnapshot> snapshots)
    {
        try { Validate(snapshots); }
        catch (ArgumentException) { return false; }
        var previous = new ItemContainer[_drops.Count];
        for (var i = 0; i < previous.Length; i++) previous[i] = _drops[i].Container;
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
        var next = new WorldLootDrop[snapshots.Count];
        _drops.EnsureCapacity(snapshots.Count);
        _byId.EnsureCapacity(snapshots.Count);
        ItemContainer[] containers;
        try { containers = store.ReplaceWorldContainers(previous, states); }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        for (var i = 0; i < next.Length; i++)
        {
            var row = snapshots[i];
            next[i] = new(row.Id, containers[i], row.Position, row.Drift, row.Revision) { StorageIdentity = row.Items.Id };
        }
        _drops.Clear();
        _drops.AddRange(next);
        _byId.Clear();
        foreach (var drop in next) _byId.Add(drop.Id, drop);
        Revision++;
        return true;
    }

    public bool ApplyChanges(IReadOnlyList<WorldLootSnapshot> upserts, IReadOnlyList<long> removed)
    {
        if (removed.Count == 0)
        {
            var motionOnly = true;
            foreach (var row in upserts)
            {
                _byId.TryGetValue(row.Id, out var found);
                if (found == null || row.Items.Id != found.StorageIdentity || row.Items.Revision != found.Container.Revision ||
                    row.Items.Slots.Count != 1 || row.Items.Slots[0]?.Id != found.ItemId ||
                    row.Items.Slots[0]?.Count != store.GetItem(found.ItemId).Count ||
                    row.Items.Slots[0]?.DefinitionId != store.GetItem(found.ItemId).DefinitionId)
                { motionOnly = false; break; }
                if (row.Revision <= found.Revision || !row.Position.IsFinite() || !row.Drift.IsFinite()) return false;
            }
            if (motionOnly)
            {
                foreach (var row in upserts)
                {
                    var drop = _byId[row.Id];
                    drop.Position = row.Position; drop.Drift = row.Drift; drop.Revision = row.Revision;
                }
                Revision++;
                return true;
            }
        }
        var rows = new Dictionary<long, WorldLootSnapshot>();
        foreach (var row in Capture()) rows.Add(row.Id, row);
        foreach (var id in removed) rows.Remove(id);
        foreach (var row in upserts)
        {
            if (rows.TryGetValue(row.Id, out var old) && row.Revision <= old.Revision) return false;
            rows[row.Id] = row;
        }
        var snapshot = new WorldLootSnapshot[rows.Count];
        rows.Values.CopyTo(snapshot, 0);
        return ApplySnapshot(snapshot);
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
