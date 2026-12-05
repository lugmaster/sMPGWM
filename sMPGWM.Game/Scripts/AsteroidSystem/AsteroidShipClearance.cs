using System;
using System.Runtime.CompilerServices;
using Godot;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.AsteroidSystem;

internal sealed class AsteroidShipClearance
{
    internal sealed class Geometry
    {
        internal readonly Vector2[][] Pieces;
        internal readonly Vector2[][] Scratch;
        internal Vector2 Origin;
        internal float Radius;
        private readonly uint _owner;
        private readonly int _shapeCount;
        private readonly Shape2D? _firstShape;

        internal Geometry(CollisionPolygon2D collider)
        {
            var ship = collider.GetParent<ShipController>();
            _owner = uint.MaxValue;
            foreach (var owner in ship.GetShapeOwners())
                if (ReferenceEquals(ship.ShapeOwnerGetOwner((uint)owner), collider)) { _owner = (uint)owner; break; }
            if (_owner == uint.MaxValue) { Pieces = Scratch = Array.Empty<Vector2[]>(); return; }
            _shapeCount = ship.ShapeOwnerGetShapeCount(_owner);
            if (_shapeCount > 0) _firstShape = ship.ShapeOwnerGetShape(_owner, 0);
            var polygon = collider.Polygon;
            if (polygon.Length < 3) { Pieces = Scratch = Array.Empty<Vector2[]>(); return; }
            foreach (var point in polygon)
                if (!point.IsFinite()) { Pieces = Scratch = Array.Empty<Vector2[]>(); return; }
            var pieces = Geometry2D.DecomposePolygonInConvex(polygon);
            Pieces = new Vector2[pieces.Count][];
            Scratch = new Vector2[pieces.Count][];
            for (var i = 0; i < Pieces.Length; i++) { Pieces[i] = pieces[i]; Scratch[i] = new Vector2[pieces[i].Length]; }
        }

        // Polygon edits rebuild native shapes; their identity avoids copying the polygon on every query.
        internal bool IsCurrent(ShipController ship) => _owner != uint.MaxValue &&
            ship.ShapeOwnerGetShapeCount(_owner) == _shapeCount &&
            (_shapeCount == 0 || ReferenceEquals(ship.ShapeOwnerGetShape(_owner, 0), _firstShape));
    }

    private static readonly NodePath ColliderPath = new("CollisionPolygon2D");
    private readonly ConditionalWeakTable<CollisionPolygon2D, Geometry> _ships = new();
    private Vector2[] _asteroid = Array.Empty<Vector2>();

    private Geometry Transform(ShipController ship, Vector2 origin)
    {
        var collider = ship.GetNode<CollisionPolygon2D>(ColliderPath);
        var geometry = _ships.GetValue(collider, static shape => new Geometry(shape));
        if (!geometry.IsCurrent(ship))
        {
            _ships.Remove(collider);
            geometry = _ships.GetValue(collider, static shape => new Geometry(shape));
        }
        var transform = ship.Transform;
        transform.Origin -= origin;
        transform *= collider.Transform;
        geometry.Origin = origin;
        geometry.Radius = 0;
        for (var p = 0; p < geometry.Pieces.Length; p++)
            for (var v = 0; v < geometry.Pieces[p].Length; v++)
            {
                geometry.Scratch[p][v] = transform * geometry.Pieces[p][v];
                geometry.Radius = Math.Max(geometry.Radius, geometry.Scratch[p][v].Length());
            }
        return geometry;
    }

    internal Geometry Prepare(ShipController ship) => Transform(ship, ship.Position);

    internal bool IsClear(Geometry geometry, AsteroidInstanceRecord record, PreparedAsteroidCatalogue assets, double allowance)
    {
        if (geometry.Pieces.Length == 0) return false;
        var radius = geometry.Radius + assets.Appearances[record.AppearanceIndex].Radius;
        if (geometry.Origin.DistanceSquaredTo(record.Position) > radius * radius) return true;
        var transform = new Transform2D(record.Rotation, record.Position - geometry.Origin);
        foreach (var points in assets.Appearances[record.AppearanceIndex].Polygons)
        {
            if (points.Length < 3) return false;
            if (_asteroid.Length < points.Length) _asteroid = new Vector2[points.Length];
            for (var i = 0; i < points.Length; i++) _asteroid[i] = transform * points[i];
            foreach (var piece in geometry.Scratch)
            {
                try { if (ConvexOverlapDepth.Measure(piece, _asteroid.AsSpan(0, points.Length)) > allowance) return false; }
                catch (ArgumentException) { return false; }
            }
        }
        return assets.Appearances[record.AppearanceIndex].Shapes.Count > 0;
    }

    internal static void Validate(Vector2[] polygon, Transform2D shipTransform, PreparedAsteroidCatalogue assets,
        AsteroidFieldLayout layout, System.Collections.Generic.IReadOnlyDictionary<long, AsteroidMiningState> mining)
    {
        var pieces = Geometry2D.DecomposePolygonInConvex(polygon);
        if (pieces.Count == 0) throw new ArgumentException("Invalid ship collision geometry.");
        var origin = shipTransform.Origin;
        shipTransform.Origin = Vector2.Zero;
        foreach (var piece in pieces)
            for (var i = 0; i < piece.Length; i++) piece[i] = shipTransform * piece[i];
        foreach (var record in layout.Instances)
        {
            if (mining.TryGetValue(record.InstanceId, out var state) && !state.Snapshot.Active) continue;
            var transform = new Transform2D(record.Rotation, record.Position - origin);
            foreach (var shape in assets.Appearances[record.AppearanceIndex].Shapes)
            {
                var points = shape.Points;
                for (var i = 0; i < points.Length; i++) points[i] = transform * points[i];
                foreach (var piece in pieces)
                    if (ConvexOverlapDepth.Measure(piece, points) > assets.AllowedContactPenetration)
                        throw new ArgumentException("Restored ship overlaps an asteroid.");
            }
        }
    }

    internal bool IsEnvelopeClear(ShipController ship, Vector2 center, float radius)
    {
        var geometry = Transform(ship, center);
        if (geometry.Pieces.Length == 0 || !float.IsFinite(radius) || radius <= 0) return false;
        var radiusSquared = (double)radius * radius;
        foreach (var piece in geometry.Scratch)
        {
            if (piece.Length < 3 || Geometry2D.IsPointInPolygon(Vector2.Zero, piece)) return false;
            for (var i = 0; i < piece.Length; i++)
            {
                var a = piece[i];
                var b = piece[(i + 1) % piece.Length];
                if (!a.IsFinite() || !b.IsFinite()) return false;
                var dx = (double)b.X - a.X;
                var dy = (double)b.Y - a.Y;
                var length = dx * dx + dy * dy;
                var t = length == 0 ? 0 : Math.Clamp(-(a.X * dx + a.Y * dy) / length, 0, 1);
                var x = a.X + dx * t;
                var y = a.Y + dy * t;
                if (x * x + y * y <= radiusSquared) return false;
            }
        }
        return true;
    }
}
