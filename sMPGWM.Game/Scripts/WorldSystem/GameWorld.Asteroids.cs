using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private AsteroidPool? _asteroidPool;
    private PreparedAsteroidCatalogue? _asteroidAssets;
    private readonly Dictionary<int, AsteroidFieldRuntime> _asteroidFields = new();
    private readonly Dictionary<Vector2I, List<int>> _asteroidChunks = new();
    private readonly HashSet<Vector2I> _asteroidDemandChunks = new();
    private readonly HashSet<Vector2I> _nextAsteroidDemandChunks = new();
    private readonly HashSet<int> _asteroidDemand = new();
    private readonly HashSet<int> _asteroidCacheDemand = new();
    private int _asteroidPrewarmCapacity;
    private readonly HashSet<int> _residentAsteroidFields = new();
    private readonly Dictionary<int, AsteroidFieldRuntime> _preparingAsteroidFields = new();
    private readonly Dictionary<int, AsteroidFieldRuntime> _retiringAsteroidFields = new();
    private readonly Queue<AsteroidFieldRuntime> _asteroidRetirementQueue = new();
    private readonly List<int> _asteroidRelease = new();
    private readonly AsteroidShipClearance _asteroidClearance = new();
    private readonly PriorityQueue<int, long> _asteroidDeadlines = new();
    private readonly HashSet<long> _dirtyAsteroids = new();
    private long _asteroidRegenerationTicks;
    private long _asteroidRetentionTicks;
    private ulong _asteroidSeed;
    public AsteroidFieldLayout? Asteroids { get; private set; }
    public PreparedAsteroidCatalogue? AsteroidAssets => _asteroidAssets;
    public string? AsteroidPreparationError { get; private set; }
    public IReadOnlyDictionary<int, AsteroidFieldRuntime> AsteroidFields => _asteroidFields;
    public event Action<int>? AsteroidFieldRegenerated;
    public event Action<int, long>? AsteroidMiningChanged;

    internal bool IsSelectableAsteroid(AsteroidInstanceRecord record, long generation, AsteroidMiningState? selectedState) =>
        IsAsteroidFieldReady(record.FieldId) && _physicalAsteroids.Contains(record.InstanceId) &&
        _asteroidRecords.TryGetValue(record.InstanceId, out var current) && ReferenceEquals(current, record) &&
        _asteroidMining.TryGetValue(record.InstanceId, out var state) && state.Snapshot.Active &&
        ReferenceEquals(state, selectedState) && state.Snapshot.Generation == generation;

    internal AsteroidInstanceRecord? PickAsteroid(Vector2 position)
    {
        AsteroidInstanceRecord? nearest = null;
        var distance = float.PositiveInfinity;
        foreach (var id in _physicalAsteroids)
        {
            if (!_asteroidRecords.TryGetValue(id, out var record)) continue;
            if (!_asteroidMining[id].Snapshot.Active || !IsAsteroidFieldReady(record.FieldId)) continue;
            var localPosition = new Transform2D(record.Rotation, Vector2.Zero).BasisXformInv(position - record.Position);
            foreach (var polygon in _asteroidAssets!.Appearances[record.AppearanceIndex].Polygons)
            {
                if (!Geometry2D.IsPointInPolygon(localPosition, polygon)) continue;
                var candidateDistance = position.DistanceSquaredTo(record.Position);
                if (candidateDistance < distance || candidateDistance == distance && record.InstanceId < nearest!.InstanceId)
                { nearest = record; distance = candidateDistance; }
                break;
            }
        }
        return nearest;
    }

    public void InstallAsteroids(PreparedAsteroidCatalogue assets, AsteroidFieldLayout layout)
    {
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(layout);
        if (Asteroids != null)
        {
            if (ReferenceEquals(Asteroids, layout) && _asteroidAssets!.Checksum == assets.Checksum) return;
            throw new InvalidOperationException("An asteroid population is already installed in this world.");
        }
        AsteroidPopulationValidator.Validate(assets.Definitions, layout.Fields, layout.Instances);
        ValidateAsteroidIndexBudget(layout.Fields);
        var staged = StageFields(assets, layout, _pendingAsteroidMining);
        var maxBodies = Math.Min(GameConfig.AsteroidMaxBodies, GameConfig.AsteroidMaxShapes / MaximumAsteroidShapes(assets));
        if (AuthoritativeItems)
        {
            var existingAgents = 0;
            foreach (var ship in _entities.Values) if (ship.Agent != null) existingAgents++;
            var configuredAgents = 0L;
            if (Population != null)
                foreach (var spawner in Population.Definition.Agents) configuredAgents += spawner.MaximumPopulation;
            var observers = (int)Math.Min(sMPGWM.Scripts.NetworkSystem.WorldTopology.MaxEntities,
                UniverseStreamingConfig.MaximumPlayers + Math.Max(existingAgents, configuredAgents));
            var demand = AsteroidResidencyDemand.Estimate(layout.Fields, observers, UniverseStreamingConfig.CacheRadius);
            if (demand.ConservativeBodies > maxBodies)
                throw new InvalidOperationException($"Asteroid native budget cannot fit seed {layout.Seed}: {observers} observer cache regions require up to " +
                    $"{demand.ConservativeBodies} bodies / {(long)demand.ConservativeBodies * MaximumAsteroidShapes(assets)} shape nodes; configured effective capacity {maxBodies}. " +
                    "Increase [asteroids] max_bodies/max_shapes or adjust authored field distribution.");
        }
        var pool = new AsteroidPool(this, assets, 0, maxBodies);
        try
        {
            _asteroidAssets = assets;
            _asteroidSeed = layout.Seed;
            _asteroidRegenerationTicks = SimulationTiming.MillisecondsToTicks(GameConfig.AsteroidRegenerationDelaySeconds * 1000);
            _asteroidRetentionTicks = SimulationTiming.MillisecondsToTicks(GameConfig.AsteroidPoolRetentionSeconds * 1000);
            _asteroidPool = pool;
            foreach (var field in staged) PublishAsteroidField(field);
            Asteroids = layout;
            UpdateAsteroidResidency(true);
            SetAsteroidFieldDescriptors(layout.Fields);
            _pendingAsteroidMining = null;
        }
        catch { ClearAsteroids(); throw; }
    }

    private static int MaximumAsteroidShapes(PreparedAsteroidCatalogue assets)
    {
        var maximum = 1;
        foreach (var appearance in assets.Appearances) maximum = Math.Max(maximum, appearance.Shapes.Count);
        return maximum;
    }

    private const long MaximumAsteroidIndexMemberships = 262144;

    private void ValidateAsteroidIndexBudget(IReadOnlyList<AsteroidFieldRecord> incoming)
    {
        var memberships = 0L;
        foreach (var field in _asteroidFields.Values) Add(field.Descriptor);
        foreach (var field in incoming) Add(field);
        void Add(AsteroidFieldRecord field)
        {
            var reach = Vector2.One * field.Radius;
            var first = UniverseChunkCoordinator.ChunkAt(field.Center - reach);
            var last = UniverseChunkCoordinator.ChunkAt(field.Center + reach);
            var width = (long)last.X - first.X + 1;
            var height = (long)last.Y - first.Y + 1;
            if (width <= 0 || height <= 0 || width > MaximumAsteroidIndexMemberships ||
                height > MaximumAsteroidIndexMemberships || width * height > MaximumAsteroidIndexMemberships - memberships)
                throw new ArgumentException("Asteroid envelopes exceed the chunk-index membership safety limit.");
            memberships += width * height;
        }
    }

    private void ValidateNewAsteroidIdentities(AsteroidFieldRuntime field)
    {
        if (_asteroidFields.ContainsKey(field.Descriptor.FieldId)) throw new ArgumentException("Asteroid field identity is already installed.");
        foreach (var record in field.Records)
            if (_asteroidRecords.ContainsKey(record.InstanceId) || _asteroidMining.ContainsKey(record.InstanceId))
                throw new ArgumentException($"Asteroid instance {record.InstanceId} is already owned by an installed field.");
    }

    private void PublishAsteroidField(AsteroidFieldRuntime field)
    {
        ValidateNewAsteroidIdentities(field);
        var published = false;
        try
        {
            _asteroidFields.Add(field.Descriptor.FieldId, field);
            published = true;
            for (var i = 0; i < field.Records.Length; i++)
            {
                var record = field.Records[i];
                _asteroidRecords.Add(record.InstanceId, record);
                _asteroidMining.Add(record.InstanceId, field.Mining[i]);
            }
            IndexAsteroidField(field.Descriptor);
            if (field.Deadline >= 0) _asteroidDeadlines.Enqueue(field.Descriptor.FieldId, field.Deadline);
        }
        catch
        {
            if (published)
            {
                for (var i = 0; i < field.Records.Length; i++)
                {
                    var record = field.Records[i];
                    if (_asteroidRecords.TryGetValue(record.InstanceId, out var current) && ReferenceEquals(current, record))
                        _asteroidRecords.Remove(record.InstanceId);
                    if (_asteroidMining.TryGetValue(record.InstanceId, out var state) && ReferenceEquals(state, field.Mining[i]))
                        _asteroidMining.Remove(record.InstanceId);
                }
                _asteroidFields.Remove(field.Descriptor.FieldId);
                foreach (var ids in _asteroidChunks.Values) ids.Remove(field.Descriptor.FieldId);
            }
            throw;
        }
    }

    private void IndexAsteroidField(AsteroidFieldRecord field)
    {
        var radius = Vector2.One * field.Radius;
        var first = UniverseChunkCoordinator.ChunkAt(field.Center - radius);
        var last = UniverseChunkCoordinator.ChunkAt(field.Center + radius);
        for (var y = first.Y; y <= last.Y; y++)
        for (var x = first.X; x <= last.X; x++)
        {
            var key = new Vector2I(x, y);
            if (!_asteroidChunks.TryGetValue(key, out var fields)) _asteroidChunks.Add(key, fields = new List<int>());
            if (!fields.Contains(field.FieldId)) fields.Add(field.FieldId);
        }
    }

    private void UpdateAsteroidResidency(bool force = false)
    {
        if (_asteroidPool == null || !AuthoritativeItems) return;
        _nextAsteroidDemandChunks.Clear();
        foreach (var ship in _entities.Values)
        {
            var center = UniverseChunkCoordinator.ChunkAt(ship.Position);
            for (var y = -UniverseStreamingConfig.ResidentRadius; y <= UniverseStreamingConfig.ResidentRadius; y++)
            for (var x = -UniverseStreamingConfig.ResidentRadius; x <= UniverseStreamingConfig.ResidentRadius; x++)
                _nextAsteroidDemandChunks.Add(center + new Vector2I(x, y));
        }
        if (!force && _asteroidDemandChunks.SetEquals(_nextAsteroidDemandChunks)) return;
        _asteroidDemandChunks.Clear();
        _asteroidDemandChunks.UnionWith(_nextAsteroidDemandChunks);
        _asteroidDemand.Clear();
        foreach (var chunk in _asteroidDemandChunks)
            if (_asteroidChunks.TryGetValue(chunk, out var fields))
                foreach (var id in fields) _asteroidDemand.Add(id);
        _asteroidCacheDemand.Clear();
        foreach (var ship in _entities.Values)
        {
            var center = UniverseChunkCoordinator.ChunkAt(ship.Position);
            for (var y = -UniverseStreamingConfig.CacheRadius; y <= UniverseStreamingConfig.CacheRadius; y++)
            for (var x = -UniverseStreamingConfig.CacheRadius; x <= UniverseStreamingConfig.CacheRadius; x++)
                if (_asteroidChunks.TryGetValue(center + new Vector2I(x, y), out var fields))
                    foreach (var id in fields) _asteroidCacheDemand.Add(id);
        }
        var prewarm = 0;
        foreach (var id in _asteroidCacheDemand) prewarm += _asteroidFields[id].Records.Length;
        _asteroidPrewarmCapacity = Math.Min(prewarm,
            Math.Min(GameConfig.AsteroidMaxBodies, GameConfig.AsteroidMaxShapes / _asteroidPool.ShapeCapacity));
        foreach (var id in _asteroidDemand)
        {
            var field = _asteroidFields[id];
            field.ReleaseTick = -1;
            if (!field.Resident) _preparingAsteroidFields.TryAdd(id, field);
        }
        foreach (var id in _residentAsteroidFields)
        {
            var field = _asteroidFields[id];
            if (!_asteroidDemand.Contains(id) && field.ReleaseTick < 0) field.ReleaseTick = _asteroidTick + _asteroidRetentionTicks;
        }
    }

    private void ContinueAsteroidPreparation()
    {
        if (_asteroidPool == null) return;
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var prepared = 0;
        while (_asteroidRetirementQueue.TryPeek(out var retiring))
        {
            while (retiring.RetirementSlot < retiring.Records.Length)
            {
                var id = retiring.Records[retiring.RetirementSlot++].InstanceId;
                _physicalAsteroids.Remove(id);
                if (_asteroidPool.Contains(id)) _asteroidPool.Release(id);
                if (++prepared >= GameConfig.AsteroidAdmissionRowsPerFrame ||
                    System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds >= GameConfig.AsteroidPreparationBudgetMs) return;
            }
            retiring.Retiring = false;
            _asteroidRetirementQueue.Dequeue();
            _retiringAsteroidFields.Remove(retiring.Descriptor.FieldId);
        }
        while (_preparingAsteroidFields.Count > 0)
        {
            using var iterator = _preparingAsteroidFields.GetEnumerator();
            iterator.MoveNext();
            var field = iterator.Current.Value;
            if (!_asteroidDemand.Contains(field.Descriptor.FieldId))
            {
                ReleaseAsteroidField(field);
                _preparingAsteroidFields.Remove(field.Descriptor.FieldId);
                return;
            }
            if (field.Retiring) return;
            var required = _asteroidPool.ActiveCount + field.Records.Length - field.PreparedSlots;
            var limit = Math.Min(GameConfig.AsteroidMaxBodies, GameConfig.AsteroidMaxShapes / _asteroidPool.ShapeCapacity);
            if (required > limit)
            {
                _asteroidRelease.Clear();
                foreach (var id in _residentAsteroidFields)
                    if (!_asteroidDemand.Contains(id)) _asteroidRelease.Add(id);
                foreach (var id in _asteroidRelease) ReleaseAsteroidField(_asteroidFields[id]);
                required = _asteroidPool.ActiveCount + field.Records.Length - field.PreparedSlots;
                if (_retiringAsteroidFields.Count > 0) return;
                if (required > limit)
                {
                    if (AsteroidPreparationError == null)
                    {
                        AsteroidPreparationError = $"Asteroid field {field.Descriptor.FieldId} requires {required} concurrent bodies; configured capacity is {limit}. Entry remains blocked.";
                        sMPGWM.Scripts.LoggingSystem.Logger.Error(AsteroidPreparationError);
                    }
                    return;
                }
                AsteroidPreparationError = null;
            }
            if (_asteroidPool.Capacity < required) _asteroidPool.EnsureCapacity(_asteroidPool.Capacity + 1);
            else if (field.PreparedSlots < field.Records.Length)
            {
                var slot = field.PreparedSlots;
                if (slot == 0)
                    foreach (var ship in _entities.Values) ValidateAsteroidClearance(ship, field.Records, field.Mining);
                if (field.Mining[slot].Snapshot.Active) _asteroidPool.Prepare(field.Records[slot], field.Generation, slot);
                field.PreparedSlots++;
                prepared++;
            }
            else
            {
                foreach (var ship in _entities.Values) ValidateAsteroidClearance(ship, field.Records, field.Mining);
                for (var slot = 0; slot < field.Records.Length; slot++)
                {
                    if (!field.Mining[slot].Snapshot.Active) continue;
                    _asteroidPool.Commit(field.Records[slot].InstanceId);
                    _physicalAsteroids.Add(field.Records[slot].InstanceId);
                }
                field.Resident = true;
                field.PreparedSlots = 0;
                _residentAsteroidFields.Add(field.Descriptor.FieldId);
                _preparingAsteroidFields.Remove(field.Descriptor.FieldId);
            }
            if (prepared >= GameConfig.AsteroidAdmissionRowsPerFrame ||
                System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds >= GameConfig.AsteroidPreparationBudgetMs) return;
        }
        while (_asteroidPool.Capacity < _asteroidPrewarmCapacity)
        {
            _asteroidPool.EnsureCapacity(_asteroidPool.Capacity + 1);
            if (System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds >= GameConfig.AsteroidPreparationBudgetMs) break;
        }
    }

    private void ReleaseAsteroidField(AsteroidFieldRuntime field)
    {
        field.Resident = false;
        field.PreparedSlots = 0;
        field.ReleaseTick = -1;
        _residentAsteroidFields.Remove(field.Descriptor.FieldId);
        if (field.Retiring) return;
        field.Retiring = true;
        field.RetirementSlot = 0;
        _retiringAsteroidFields.Add(field.Descriptor.FieldId, field);
        _asteroidRetirementQueue.Enqueue(field);
    }

    public void ClearAsteroids()
    {
        _asteroidPool?.Dispose();
        _asteroidPool = null;
        AsteroidPreparationError = null;
        _asteroidAssets = null;
        Asteroids = null;
        _asteroidMining.Clear(); _asteroidRecords.Clear(); _physicalAsteroids.Clear();
        _preparingAsteroidFields.Clear();
        _retiringAsteroidFields.Clear();
        _asteroidRetirementQueue.Clear();
        _asteroidFields.Clear(); _asteroidChunks.Clear(); _residentAsteroidFields.Clear(); _asteroidDeadlines.Clear();
        _asteroidCacheDemand.Clear(); _asteroidPrewarmCapacity = 0;
        _asteroidDemand.Clear(); _asteroidDemandChunks.Clear(); _nextAsteroidDemandChunks.Clear(); _dirtyAsteroids.Clear();
        _asteroidReconcileQueued = false;
        _pendingAsteroidMining = null;
        _asteroidTick = -1;
        ClearAsteroidDiscovery();
    }

    internal void ValidateAsteroidClearance(ShipController ship)
    {
        if (_asteroidAssets == null) return;
        var geometry = _asteroidClearance.Prepare(ship);
        if (geometry.Pieces.Length == 0) throw new ArgumentException($"Ship '{ship.EntityId}' has invalid collision geometry.");
        var minimum = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        var maximum = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
        foreach (var piece in geometry.Scratch)
            foreach (var point in piece) { minimum = minimum.Min(point); maximum = maximum.Max(point); }
        var first = UniverseChunkCoordinator.ChunkAt(geometry.Origin + minimum);
        var last = UniverseChunkCoordinator.ChunkAt(geometry.Origin + maximum);
        for (var y = first.Y; y <= last.Y; y++)
        for (var x = first.X; x <= last.X; x++)
        {
            if (!_asteroidChunks.TryGetValue(new Vector2I(x, y), out var ids)) continue;
            foreach (var id in ids)
            {
                var field = _asteroidFields[id];
                for (var i = 0; i < field.Records.Length; i++)
                    if (field.Mining[i].Snapshot.Active && !_asteroidClearance.IsClear(geometry, field.Records[i],
                        _asteroidAssets, _asteroidAssets.AllowedContactPenetration))
                        throw new ArgumentException($"Ship '{ship.EntityId}' overlaps asteroid {field.Records[i].InstanceId}.");
            }
        }
    }

    private void ValidateAsteroidClearance(ShipController ship, AsteroidInstanceRecord[] records, AsteroidMiningState[] mining)
    {
        var geometry = _asteroidClearance.Prepare(ship);
        for (var i = 0; i < records.Length; i++)
            if (mining[i].Snapshot.Active && !_asteroidClearance.IsClear(geometry, records[i], _asteroidAssets!, _asteroidAssets!.AllowedContactPenetration))
                throw new ArgumentException($"Ship '{ship.EntityId}' overlaps asteroid {records[i].InstanceId} or has invalid collision geometry.");
    }
}
