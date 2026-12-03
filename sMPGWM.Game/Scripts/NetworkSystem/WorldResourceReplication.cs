using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

internal sealed class WorldResourceReplication
{
    private readonly Dictionary<long, long> _publishedStations = new();
    private readonly List<SpaceStationSnapshot> _stations = new();
    private readonly List<SpaceStationSnapshot> _incomingStations = new();
    private readonly Dictionary<long, SpaceStationSnapshot> _receivedStations = new();
    private readonly Dictionary<long, long> _publishedMining = new();
    private readonly Dictionary<long, long> _publishedLoot = new();
    private readonly Dictionary<long, long> _receivedLoot = new();
    private readonly List<AsteroidMiningSnapshot> _mining = new();
    private readonly List<WorldLootSnapshot> _loot = new();
    private readonly List<long> _removed = new();
    private readonly HashSet<long> _currentLoot = new();
    private readonly List<AsteroidMiningSnapshot> _incomingMining = new();
    private readonly List<WorldLootSnapshot> _incomingLoot = new();
    private readonly List<long> _incomingRemoved = new();
    private readonly HashSet<long> _incomingIds = new();
    private readonly WorldResourceBatchCursor _cursor = new();
    private long _batch, _publishedLootRevision = -1;
    private bool _baseline;
    public bool HasBaseline { get; private set; }
    public int ChunkCount { get; private set; }

    public void PrepareBaseline(GameWorld world)
    {
        ClearOutgoing();
        foreach (var state in world.AsteroidMiningStates.Values) _mining.Add(state.Snapshot);
        foreach (var drop in world.Loot.Drops) _loot.Add(drop.Capture(world.ItemStore));
        for (var i = 0; i < world.SpaceStations.Count; i++) _stations.Add(SpaceStationSnapshot.Capture(world.SpaceStations[i]));
        BeginPublication(true);
    }

    public bool PrepareChanges(GameWorld world)
    {
        ClearOutgoing();
        foreach (var pair in world.AsteroidMiningStates)
        {
            var state = pair.Value.Snapshot;
            if (_publishedMining.TryGetValue(state.Id, out var revision) && revision == state.Revision) continue;
            _mining.Add(state);
            _publishedMining[state.Id] = state.Revision;
        }
        if (_publishedLootRevision != world.Loot.Revision)
        {
            _currentLoot.Clear();
            foreach (var drop in world.Loot.Drops)
            {
                _currentLoot.Add(drop.Id);
                if (_publishedLoot.TryGetValue(drop.Id, out var revision) && revision == drop.Revision) continue;
                _loot.Add(drop.Capture(world.ItemStore));
                _publishedLoot[drop.Id] = drop.Revision;
            }
            foreach (var id in _publishedLoot.Keys)
                if (!_currentLoot.Contains(id)) _removed.Add(id);
            foreach (var id in _removed) _publishedLoot.Remove(id);
            _publishedLootRevision = world.Loot.Revision;
        }
        for (var i = 0; i < world.SpaceStations.Count; i++)
        {
            var station = world.SpaceStations[i];
            if (_publishedStations.TryGetValue(station.Id, out var revision) && revision == station.Revision) continue;
            _stations.Add(SpaceStationSnapshot.Capture(station));
            _publishedStations[station.Id] = station.Revision;
        }
        if (_mining.Count == 0 && _loot.Count == 0 && _removed.Count == 0 && _stations.Count == 0) return false;
        BeginPublication(false);
        return true;
    }

    private void BeginPublication(bool baseline)
    {
        _batch = checked(_batch + 1);
        _baseline = baseline;
        var rows = Math.Max(_stations.Count, Math.Max(_mining.Count, Math.Max(_loot.Count, _removed.Count)));
        ChunkCount = Math.Max(1, (rows + WorldResourceCodec.RowsPerChunk - 1) / WorldResourceCodec.RowsPerChunk);
    }

    public Array EncodeChunk(string session, int index) => WorldResourceCodec.Encode(session, _batch, _baseline,
        index, ChunkCount, _mining, _loot, _removed, _stations);

    public WorldResourceAdmission Apply(WorldResourcePacket packet, GameWorld world)
    {
        var admission = _cursor.Admit(packet.Batch, packet.Baseline, packet.Index, packet.Chunks);
        if (admission is WorldResourceAdmission.Ignored or WorldResourceAdmission.Rejected) return admission;
        if (packet.Index == 0) ClearIncoming();
        _incomingMining.AddRange(packet.Asteroids);
        _incomingLoot.AddRange(packet.Loot);
        _incomingRemoved.AddRange(packet.Removed);
        _incomingStations.AddRange(packet.Stations);
        if (admission != WorldResourceAdmission.Complete) return admission;
        try
        {
            if (!ApplyCompleted(world, packet.Baseline)) return WorldResourceAdmission.Rejected;
            HasBaseline |= packet.Baseline;
            return WorldResourceAdmission.Complete;
        }
        finally { ClearIncoming(); }
    }

    private bool ApplyCompleted(GameWorld world, bool baseline)
    {
        if (!baseline && !HasBaseline || _incomingMining.Count > AsteroidBaselineProtocol.MaxInstances ||
            _incomingLoot.Count > WorldResourceCodec.MaxDrops || _incomingRemoved.Count > WorldResourceCodec.MaxDrops ||
            _incomingStations.Count > SpaceStationSnapshot.MaxStations) return false;
        _incomingIds.Clear();
        foreach (var row in _incomingLoot) if (!_incomingIds.Add(row.Id)) return false;
        foreach (var id in _incomingRemoved) if (!_incomingIds.Add(id)) return false;
        _incomingIds.Clear();
        foreach (var row in _incomingStations)
        {
            if (!row.IsValid || !_incomingIds.Add(row.Id)) return false;
            if (!baseline && _receivedStations.TryGetValue(row.Id, out var previous) &&
                row.Revision > previous.Revision && previous.Destroyed && !row.Destroyed) return false;
        }
        if (!baseline)
            for (var i = _incomingStations.Count - 1; i >= 0; i--)
                if (_receivedStations.TryGetValue(_incomingStations[i].Id, out var previous) &&
                    _incomingStations[i].Revision <= previous.Revision) _incomingStations.RemoveAt(i);
        if (!world.ValidateSpaceStations(CollectionsMarshal.AsSpan(_incomingStations), baseline)) return false;
        if (!world.ValidateAsteroidMiningStates(CollectionsMarshal.AsSpan(_incomingMining), baseline)) return false;
        if (baseline)
        {
            if (!world.Loot.ApplySnapshot(_incomingLoot)) return false;
            _receivedLoot.Clear();
        }
        else
        {
            for (var i = _incomingLoot.Count - 1; i >= 0; i--)
                if (_receivedLoot.TryGetValue(_incomingLoot[i].Id, out var previous) && _incomingLoot[i].Revision <= previous)
                    _incomingLoot.RemoveAt(i);
            if ((_incomingLoot.Count > 0 || _incomingRemoved.Count > 0) &&
                !world.Loot.ApplyChanges(_incomingLoot, _incomingRemoved)) return false;
        }
        if (!world.ApplyAsteroidMiningStates(CollectionsMarshal.AsSpan(_incomingMining), baseline)) return false;
        if (!world.ApplySpaceStations(CollectionsMarshal.AsSpan(_incomingStations), baseline)) return false;
        if (baseline) _receivedStations.Clear();
        foreach (var row in _incomingStations) _receivedStations[row.Id] = row;
        foreach (var row in _incomingLoot) _receivedLoot[row.Id] = row.Revision;
        // Completed batch order rejects stale packets, so only live loot needs revision state.
        foreach (var id in _incomingRemoved) _receivedLoot.Remove(id);
        return true;
    }

    private void ClearOutgoing()
    {
        _mining.Clear(); _loot.Clear(); _removed.Clear(); _stations.Clear();
        ChunkCount = 0;
    }

    private void ClearIncoming()
    {
        _incomingMining.Clear(); _incomingLoot.Clear(); _incomingRemoved.Clear(); _incomingIds.Clear(); _incomingStations.Clear();
    }

    public void Reset()
    {
        _publishedMining.Clear(); _publishedLoot.Clear(); _receivedLoot.Clear(); _currentLoot.Clear();
        _publishedStations.Clear(); _receivedStations.Clear();
        ClearOutgoing(); ClearIncoming();
        _batch = 0;
        _publishedLootRevision = -1;
        _baseline = HasBaseline = false;
        _cursor.Reset();
    }
}
