using System;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private AsteroidPool? _asteroidPool;
    private PreparedAsteroidCatalogue? _asteroidAssets;
    public AsteroidFieldLayout? Asteroids { get; private set; }
    public PreparedAsteroidCatalogue? AsteroidAssets => _asteroidAssets;

    internal bool IsSelectableAsteroid(AsteroidInstanceRecord record, long generation, AsteroidMiningState? selectedState) =>
        _asteroidRecords.TryGetValue(record.InstanceId, out var current) && ReferenceEquals(current, record) &&
        _asteroidMining.TryGetValue(record.InstanceId, out var state) && state.Snapshot.Active &&
        ReferenceEquals(state, selectedState) && state.Snapshot.Generation == generation;

    internal AsteroidInstanceRecord? PickAsteroid(Vector2 position)
    {
        AsteroidInstanceRecord? nearest = null;
        var distance = float.PositiveInfinity;
        foreach (var record in _asteroidRecords.Values)
        {
            if (!_asteroidMining.TryGetValue(record.InstanceId, out var state) || !state.Snapshot.Active) continue;
            foreach (var polygon in _asteroidPolygons[record.InstanceId])
            {
                if (!Geometry2D.IsPointInPolygon(position, polygon)) continue;
                var candidateDistance = position.DistanceSquaredTo(record.Position);
                if (candidateDistance < distance || candidateDistance == distance && record.InstanceId < nearest!.InstanceId)
                {
                    nearest = record;
                    distance = candidateDistance;
                }
                break;
            }
        }
        return nearest;
    }

    public void InstallAsteroids(PreparedAsteroidCatalogue assets, AsteroidBaseline baseline)
    {
        var fields = new AsteroidFieldRecord[baseline.Fields.Count];
        var instances = new AsteroidInstanceRecord[baseline.Instances.Count];
        var nextId = 1L;
        for (var i = 0; i < fields.Length; i++) fields[i] = baseline.Fields[i];
        for (var i = 0; i < instances.Length; i++)
        {
            instances[i] = baseline.Instances[i];
            nextId = Math.Max(nextId, checked(instances[i].InstanceId + 1));
        }
        InstallAsteroids(assets, new AsteroidFieldLayout(0, nextId, fields, instances));
    }

    public void InstallAsteroids(PreparedAsteroidCatalogue assets, AsteroidFieldLayout layout)
    {
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(layout);
        if (Asteroids != null)
        {
            if (SameAsteroids(layout) && _asteroidAssets!.Checksum == assets.Checksum) return;
            throw new InvalidOperationException("A different asteroid population is already installed in this world.");
        }
        ValidateAsteroidLayout(assets, layout);
        if (_pendingAsteroidMining != null)
        {
            if (_pendingAsteroidMining.Count != layout.Instances.Count) throw new ArgumentException("Incomplete asteroid mining baseline.");
            foreach (var record in layout.Instances)
                if (!_pendingAsteroidMining.ContainsKey(record.InstanceId)) throw new ArgumentException("Unknown asteroid mining identity.");
        }
        foreach (var ship in _entities.Values) ValidateAsteroidClearance(ship, assets, layout, _pendingAsteroidMining);
        var pool = new AsteroidPool(this, assets, layout.Instances);
        try
        {
            foreach (var instance in layout.Instances)
                if (_pendingAsteroidMining == null || _pendingAsteroidMining[instance.InstanceId].Snapshot.Active) pool.Activate(instance);
        }
        catch { pool.Dispose(); throw; }
        _asteroidPool = pool;
        _asteroidAssets = assets;
        Asteroids = layout;
        InitializeAsteroidMining();
    }

    public void ClearAsteroids()
    {
        _asteroidPool?.Dispose();
        _asteroidPool = null;
        _asteroidAssets = null;
        Asteroids = null;
        _asteroidMining.Clear();
        _asteroidRecords.Clear();
        _asteroidPolygons.Clear();
        _physicalAsteroids.Clear();
        _asteroidReconcileQueued = false;
        _pendingAsteroidMining = null;
        _asteroidTick = -1;
        _nextAsteroidCheck = long.MaxValue;
    }

    internal void ValidateAsteroidClearance(ShipController ship)
    {
        if (Asteroids != null) ValidateAsteroidClearance(ship, _asteroidAssets!, Asteroids, _asteroidMining);
    }

    private static void ValidateAsteroidClearance(ShipController ship, PreparedAsteroidCatalogue assets, AsteroidFieldLayout layout, System.Collections.Generic.IReadOnlyDictionary<long, AsteroidMiningState>? mining = null)
    {
        var collider = ship.GetNode<CollisionPolygon2D>("CollisionPolygon2D");
        var polygon = collider.Polygon;
        var transform = ship.Transform * collider.Transform;
        for (var i = 0; i < polygon.Length; i++) polygon[i] = transform * polygon[i];
        ValidateAsteroidClearance(polygon, ship.EntityId, assets, layout, mining);
    }

    private static void ValidateAsteroidClearance(Vector2[] ship, string identity, PreparedAsteroidCatalogue assets, AsteroidFieldLayout layout, System.Collections.Generic.IReadOnlyDictionary<long, AsteroidMiningState>? mining = null)
    {
        if (layout.Instances.Count == 0) return;
        if (ship.Length < 3) throw new ArgumentException($"Ship '{identity}' has invalid collision geometry.");
        // Polygon decomposition loses precision at universe-scale coordinates.
        var origin = ship[0];
        var localShip = new Vector2[ship.Length];
        for (var i = 0; i < ship.Length; i++) localShip[i] = ship[i] - origin;
        var shipPieces = Geometry2D.DecomposePolygonInConvex(localShip);
        if (shipPieces.Count == 0) throw new ArgumentException($"Ship '{identity}' has invalid collision geometry.");
        foreach (var instance in layout.Instances)
        {
            if (mining != null && mining.TryGetValue(instance.InstanceId, out var state) && !state.Snapshot.Active) continue;
            var transform = new Transform2D(instance.Rotation, instance.Position - origin);
            foreach (var shape in assets.Appearances[instance.AppearanceIndex].Shapes)
            {
                var asteroid = shape.Points;
                for (var i = 0; i < asteroid.Length; i++) asteroid[i] = transform * asteroid[i];
                foreach (var piece in shipPieces)
                {
                    var depth = ConvexOverlapDepth.Measure(piece, asteroid);
                    if (depth > assets.AllowedContactPenetration)
                        throw new ArgumentException($"Ship '{identity}' penetrates asteroid {instance.InstanceId} by {depth:F4} pixels " +
                            $"(physics allowance {assets.AllowedContactPenetration:F4}); cannot activate this world.");
                }
            }
        }
    }

    private static void ValidateAsteroidLayout(PreparedAsteroidCatalogue assets, AsteroidFieldLayout layout)
    {
        _ = new RestoredAsteroidState(assets.Checksum, layout);
        var session = new Guid("36db4ea3-c509-4842-80f1-3a85146b74bd");
        var collector = new AsteroidBaselineCollector(session, assets.Definitions);
        var chunks = AsteroidBaselineProtocol.ChunkCount(layout.Instances.Count);
        if (collector.Begin(1, AsteroidBaselineProtocol.Version, session, 1, layout.Instances.Count,
                chunks, layout.Fields) == AsteroidBaselineAdmission.Rejected)
            throw new ArgumentException(collector.Error);
        for (var chunk = 0; chunk < chunks; chunk++)
        {
            var offset = chunk * AsteroidBaselineProtocol.RowsPerChunk;
            var rows = new AsteroidInstanceRecord[Math.Min(AsteroidBaselineProtocol.RowsPerChunk, layout.Instances.Count - offset)];
            for (var i = 0; i < rows.Length; i++) rows[i] = layout.Instances[offset + i];
            if (collector.Chunk(1, session, 1, chunk, rows) == AsteroidBaselineAdmission.Rejected)
                throw new ArgumentException(collector.Error);
        }
        if (collector.Completed == null) throw new ArgumentException("Incomplete asteroid layout.");
    }

    private bool SameAsteroids(AsteroidFieldLayout layout)
    {
        if (Asteroids!.Fields.Count != layout.Fields.Count || Asteroids.Instances.Count != layout.Instances.Count) return false;
        for (var i = 0; i < layout.Fields.Count; i++) if (Asteroids.Fields[i] != layout.Fields[i]) return false;
        for (var i = 0; i < layout.Instances.Count; i++) if (Asteroids.Instances[i] != layout.Instances[i]) return false;
        return true;
    }
}
