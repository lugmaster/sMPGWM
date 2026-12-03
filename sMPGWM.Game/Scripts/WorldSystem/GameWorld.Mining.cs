using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private readonly Dictionary<long, AsteroidMiningState> _asteroidMining = new();
    private readonly Dictionary<long, AsteroidInstanceRecord> _asteroidRecords = new();
    private readonly Dictionary<long, Vector2[][]> _asteroidPolygons = new();
    private readonly HashSet<long> _physicalAsteroids = new();
    private readonly HashSet<long> _incomingAsteroidIds = new();
    private Dictionary<long, AsteroidMiningState>? _pendingAsteroidMining;
    private bool _asteroidReconcileQueued;
    private long _asteroidTick = -1;
    private long _nextAsteroidCheck = long.MaxValue;
    private Func<int, bool>? _storeMinedOre;
    private string _minedResource = "";
    private Vector2 _minedPosition, _minedOutward;
    public IReadOnlyDictionary<long, AsteroidMiningState> AsteroidMiningStates => _asteroidMining;

    private void InitializeAsteroidMining()
    {
        foreach (var record in Asteroids!.Instances)
        {
            _asteroidRecords.Add(record.InstanceId, record);
            var shapes = _asteroidAssets!.Appearances[record.AppearanceIndex].Shapes;
            var polygons = new Vector2[shapes.Count][];
            var transform = new Transform2D(record.Rotation, record.Position);
            for (var i = 0; i < polygons.Length; i++)
            {
                polygons[i] = shapes[i].Points;
                for (var j = 0; j < polygons[i].Length; j++) polygons[i][j] = transform * polygons[i][j];
            }
            _asteroidPolygons.Add(record.InstanceId, polygons);
            if (_pendingAsteroidMining == null || _pendingAsteroidMining[record.InstanceId].Snapshot.Active)
                _physicalAsteroids.Add(record.InstanceId);
            if (_pendingAsteroidMining != null)
            {
                _asteroidMining.Add(record.InstanceId, _pendingAsteroidMining[record.InstanceId]);
                if (!_pendingAsteroidMining[record.InstanceId].Snapshot.Active)
                    _nextAsteroidCheck = Math.Min(_nextAsteroidCheck, _pendingAsteroidMining[record.InstanceId].Snapshot.RespawnTick);
                continue;
            }
            if (!AuthoritativeItems) continue;
            var appearance = _asteroidAssets!.Definitions.Appearances[record.AppearanceIndex];
            var type = _asteroidAssets.Definitions.Types.GetById(appearance.TypeId);
            if (type.ResourceItemId != null && (!GameplayDefinitions.Current.Items.TryGetById(type.ResourceItemId, out var item) ||
                item is not ResourceItemDefinition)) throw new ArgumentException($"Asteroid type '{type.Id}' references invalid resource_item_id '{type.ResourceItemId}'.");
            var hardness = Random.Shared.NextInt64(type.Hardness.Min, (long)type.Hardness.Max + 1);
            var resources = (int)Random.Shared.NextInt64(type.ResourceAmount.Min, (long)type.ResourceAmount.Max + 1);
            _asteroidMining.Add(record.InstanceId, new(record.InstanceId, hardness, resources));
        }
        _pendingAsteroidMining = null;
    }

    public bool MineAsteroid(long id, MiningLaserItemDefinition tool, double durationSeconds, Vector2 contact, long tick)
    {
        if (!AuthoritativeItems || !contact.IsFinite() || !_asteroidMining.TryGetValue(id, out var state)) return false;
        var record = _asteroidRecords[id];
        var appearance = _asteroidAssets!.Definitions.Appearances[record.AppearanceIndex];
        _minedResource = _asteroidAssets.Definitions.Types.GetById(appearance.TypeId).ResourceItemId ?? "";
        _minedOutward = (contact - record.Position).Normalized();
        if (_minedOutward.IsZeroApprox()) _minedOutward = Vector2.Right;
        // Use the supporting plane of every convex piece so even concave contacts spawn outside the body.
        var support = float.MinValue;
        foreach (var polygon in _asteroidPolygons[id])
            foreach (var point in polygon) support = Math.Max(support, point.Dot(_minedOutward));
        _minedPosition = contact + _minedOutward * Math.Max(5, support - contact.Dot(_minedOutward) + 5);
        _storeMinedOre ??= StoreMinedOre;
        if (!state.Mine(tool.Impact, durationSeconds, tool.EfficiencyPercent, tick, _storeMinedOre)) return false;
        if (!state.Snapshot.Active)
        {
            _asteroidPool!.Suppress(id);
            _nextAsteroidCheck = Math.Min(_nextAsteroidCheck, state.Snapshot.RespawnTick);
            QueueAsteroidReconcile();
        }
        return true;
    }

    private bool StoreMinedOre(int quantity) => _minedResource == "" || SpawnResourceLoot(_minedResource, quantity, _minedPosition, _minedOutward);

    public void StepAsteroids(long tick)
    {
        if (!AuthoritativeItems || _asteroidPool == null) return;
        _asteroidTick = tick;
        if (tick >= _nextAsteroidCheck) QueueAsteroidReconcile();
    }

    private bool AsteroidVolumeClear(AsteroidInstanceRecord record)
    {
        foreach (var ship in _entities.Values)
        {
            var collider = ship.GetNode<CollisionPolygon2D>("CollisionPolygon2D");
            var polygon = collider.Polygon;
            var shipTransform = ship.Transform * collider.Transform;
            for (var i = 0; i < polygon.Length; i++) polygon[i] = shipTransform * polygon[i];
            var pieces = Geometry2D.DecomposePolygonInConvex(polygon);
            foreach (var asteroid in _asteroidPolygons[record.InstanceId])
            {
                foreach (var piece in pieces)
                    if (ConvexOverlapDepth.Measure(piece, asteroid) > 0) return false;
            }
        }
        return true;
    }

    private void QueueAsteroidReconcile()
    {
        if (_asteroidReconcileQueued) return;
        if (!Engine.IsInPhysicsFrame()) { ReconcileAsteroids(); return; }
        _asteroidReconcileQueued = true;
        Callable.From(ReconcileAsteroids).CallDeferred();
    }

    private void ReconcileAsteroids()
    {
        _asteroidReconcileQueued = false;
        if (_asteroidPool == null) return;
        _nextAsteroidCheck = long.MaxValue;
        foreach (var pair in _asteroidMining)
        {
            if (AuthoritativeItems && !pair.Value.Snapshot.Active && _asteroidTick >= pair.Value.Snapshot.RespawnTick &&
                AsteroidVolumeClear(_asteroidRecords[pair.Key])) pair.Value.Respawn(_asteroidTick);
            if (!pair.Value.Snapshot.Active && _physicalAsteroids.Remove(pair.Key)) _asteroidPool.Release(pair.Key);
            else if (pair.Value.Snapshot.Active && !_physicalAsteroids.Contains(pair.Key))
            {
                _asteroidPool.Activate(_asteroidRecords[pair.Key]);
                _physicalAsteroids.Add(pair.Key);
            }
            if (!pair.Value.Snapshot.Active)
                _nextAsteroidCheck = Math.Min(_nextAsteroidCheck, Math.Max(pair.Value.Snapshot.RespawnTick, _asteroidTick + 30));
        }
    }

    public AsteroidMiningSnapshot[] CaptureAsteroidMining()
    {
        var result = new AsteroidMiningSnapshot[_asteroidMining.Count];
        var index = 0;
        foreach (var state in _asteroidMining.Values) result[index++] = state.Snapshot;
        return result;
    }

    public bool ApplyAsteroidMining(AsteroidMiningSnapshot snapshot)
    {
        if (!AsteroidMiningState.IsValid(snapshot) || !_asteroidRecords.ContainsKey(snapshot.Id)) return false;
        if (_asteroidMining.TryGetValue(snapshot.Id, out var current))
        {
            if (!current.Apply(snapshot)) return false;
        }
        else _asteroidMining.Add(snapshot.Id, new(snapshot));
        if (!snapshot.Active) _asteroidPool!.Suppress(snapshot.Id);
        QueueAsteroidReconcile();
        return true;
    }

    public bool ValidateAsteroidMiningStates(ReadOnlySpan<AsteroidMiningSnapshot> snapshots, bool baseline)
    {
        if (snapshots.Length > AsteroidBaselineProtocol.MaxInstances) return false;
        _incomingAsteroidIds.Clear();
        foreach (var snapshot in snapshots)
            if (!AsteroidMiningState.IsValid(snapshot) || !_incomingAsteroidIds.Add(snapshot.Id)) return false;
        if (Asteroids == null)
        {
            if (baseline) return true;
            if (_pendingAsteroidMining == null) return false;
            foreach (var snapshot in snapshots)
                if (!_pendingAsteroidMining.ContainsKey(snapshot.Id)) return false;
            return true;
        }
        if (baseline && snapshots.Length != _asteroidRecords.Count) return false;
        foreach (var snapshot in snapshots)
            if (!_asteroidRecords.ContainsKey(snapshot.Id)) return false;
        return true;
    }

    public bool ApplyAsteroidMiningStates(ReadOnlySpan<AsteroidMiningSnapshot> snapshots, bool baseline)
    {
        if (!ValidateAsteroidMiningStates(snapshots, baseline)) return false;
        if (Asteroids == null)
        {
            if (baseline)
            {
                var pending = new Dictionary<long, AsteroidMiningState>(snapshots.Length);
                foreach (var snapshot in snapshots) pending.Add(snapshot.Id, new(snapshot));
                _pendingAsteroidMining = pending;
                return true;
            }
            foreach (var snapshot in snapshots) _pendingAsteroidMining![snapshot.Id].Apply(snapshot);
            return true;
        }
        var changed = false;
        foreach (var snapshot in snapshots)
        {
            if (_asteroidMining.TryGetValue(snapshot.Id, out var current))
            {
                if (!current.Apply(snapshot)) continue;
            }
            else _asteroidMining.Add(snapshot.Id, new(snapshot));
            if (!snapshot.Active) _asteroidPool!.Suppress(snapshot.Id);
            changed = true;
        }
        if (changed) QueueAsteroidReconcile();
        return true;
    }

}
