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
    private readonly HashSet<AsteroidFieldRuntime> _retiringAsteroidFields = new();
    private readonly Queue<AsteroidFieldRuntime> _asteroidRetirementQueue = new();
    private readonly List<int> _asteroidRelease = new();
    private readonly AsteroidShipClearance _asteroidClearance = new();
    private readonly PriorityQueue<AsteroidFieldRuntime, long> _asteroidDeadlines = new();
    private readonly Queue<AsteroidFieldRuntime> _asteroidRegenerationQueue = new();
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
        _asteroidInstances.TryGetValue(record.InstanceId, out var owner) && owner.Field.LogicalInstalled &&
        ReferenceEquals(owner.Record, record) && owner.Mining.Snapshot.Active &&
        ReferenceEquals(owner.Mining, selectedState) && owner.Mining.Snapshot.Generation == generation;

    internal void SetAsteroidHover(AsteroidInstanceRecord? asteroid, Material? material) =>
        _asteroidPool?.SetHovered(asteroid?.InstanceId ?? 0, material);

    internal AsteroidInstanceRecord? PickAsteroid(Vector2 position)
    {
        if (!position.IsFinite() || !_asteroidChunks.TryGetValue(UniverseChunkCoordinator.ChunkAt(position), out var fields))
            return null;
        AsteroidInstanceRecord? nearest = null;
        var distance = float.PositiveInfinity;
        foreach (var fieldId in fields)
        {
            var field = _asteroidFields[fieldId];
            if (!field.LogicalInstalled || !field.Resident || !field.Synchronized) continue;
            for (var i = 0; i < field.Records.Length; i++)
            {
                var record = field.Records[i];
                var candidateDistance = position.DistanceSquaredTo(record.Position);
                var appearance = _asteroidAssets!.Appearances[record.AppearanceIndex];
                if (candidateDistance > appearance.Radius * appearance.Radius || candidateDistance > distance) continue;
                if (candidateDistance == distance && nearest != null && record.InstanceId >= nearest.InstanceId) continue;
                if (!field.Mining[i].Snapshot.Active || !_physicalAsteroids.Contains(record.InstanceId)) continue;
                var localPosition = new Transform2D(record.Rotation, Vector2.Zero).BasisXformInv(position - record.Position);
                foreach (var polygon in appearance.Polygons)
                {
                    if (!Geometry2D.IsPointInPolygon(localPosition, polygon)) continue;
                    nearest = record;
                    distance = candidateDistance;
                    break;
                }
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
            foreach (var (_, definition, _) in _stationSpawners)
                configuredAgents += definition.PopulationLimit;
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
            if (_asteroidInstances.ContainsKey(record.InstanceId))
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
                _asteroidInstances.Add(record.InstanceId, new AsteroidInstanceOwner(field, i));
            }
            IndexAsteroidField(field.Descriptor);
            if (field.Deadline >= 0) _asteroidDeadlines.Enqueue(field, field.Deadline);
        }
        catch
        {
            if (published)
            {
                for (var i = 0; i < field.Records.Length; i++)
                {
                    var record = field.Records[i];
                    if (_asteroidInstances.TryGetValue(record.InstanceId, out var owner) && ReferenceEquals(owner.Field, field))
                        _asteroidInstances.Remove(record.InstanceId);
                }
                _asteroidFields.Remove(field.Descriptor.FieldId);
                UnindexAsteroidField(field.Descriptor);
            }
            throw;
        }
    }

    private void IndexAsteroidField(AsteroidFieldRecord field)
    {
        AsteroidFieldIndexRevision++;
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
            if (!field.Resident) RequestAsteroidPreparation(field);
        }
        foreach (var id in _residentAsteroidFields)
        {
            var field = _asteroidFields[id];
            if (!_asteroidDemand.Contains(id) && field.ReleaseTick < 0) field.ReleaseTick = _asteroidTick + _asteroidRetentionTicks;
        }
    }

    public void ClearAsteroids()
    {
        _asteroidPool?.Dispose();
        _asteroidPool = null;
        AsteroidPreparationError = null;
        _asteroidAssets = null;
        Asteroids = null;
        _asteroidInstances.Clear(); _physicalAsteroids.Clear();
        _preparingAsteroidFields.Clear();
        _asteroidPreparationQueue.Clear();
        _queuedAsteroidPreparations.Clear();
        _asteroidWorkKind = 0;
        _retiringAsteroidFields.Clear();
        _asteroidRetirementQueue.Clear();
        _asteroidRegenerationQueue.Clear();
        ResetAsteroidQueries();
        _asteroidWorkFrame = ulong.MaxValue;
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
                var records = field.RegenerationSlot >= 0 ? field.Arrangement!.GetRecords() : field.Records;
                for (var i = 0; i < records.Length; i++)
                    if ((field.RegenerationSlot >= 0 || field.Mining[i].Snapshot.Active) && !_asteroidClearance.IsClear(geometry, records[i],
                        _asteroidAssets, _asteroidAssets.AllowedContactPenetration))
                        throw new ArgumentException($"Ship '{ship.EntityId}' overlaps asteroid {records[i].InstanceId}.");
            }
        }
    }

}
