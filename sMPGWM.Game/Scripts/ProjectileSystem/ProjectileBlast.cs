using System;
using Godot;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.ProjectileSystem;

internal static class ProjectileBlast
{
    internal static bool Apply(GameWorld world, Vector2 center, float radius, string shooterId, int factionId,
        TargetCategories targets, TargetCategories affectedTargets,
        ShipController? directShip, long directStationId, DamageRequest damage, long tick,
        Span<ShipController> recipients, out int survivors)
    {
        survivors = 0;
        if (!world.AuthoritativeItems) return false;
        var shieldContact = false;
        var extent = Vector2.One * radius;
        var bounds = new Rect2(center - extent, extent * 2);
        var count = 0;
        foreach (var ship in world.Ships)
        {
            var runtime = ship.ShipRuntime;
            var direct = ReferenceEquals(ship, directShip);
            var categories = direct ? targets : affectedTargets;
            if (!runtime.IsAlive || !categories.Allows(factionId, runtime.FactionId, ship.EntityId == shooterId)) continue;
            if (!direct)
            {
                if (radius == 0) continue;
                var assets = ShipPreparation.Get(ship.Definition.Presentation);
                var transform = ship.GlobalTransform;
                if (!bounds.Intersects(transform * assets.ColliderBounds, true) ||
                    !Overlaps(assets.Collider, transform, center, radius)) continue;
            }
            recipients[count++] = ship;
        }

        for (var i = 0; i < count; i++)
        {
            var ship = recipients[i];
            var runtime = ship.ShipRuntime;
            if (damage.Damage > 0)
            {
                var result = runtime.ResolveDamage(damage);
                if (ReferenceEquals(ship, directShip)) shieldContact = result.ShieldContact;
            }
            if (runtime.IsAlive) recipients[survivors++] = ship;
        }
        recipients[survivors..count].Clear();

        if (damage.Damage == 0) return shieldContact;
        var stations = world.SpaceStations;
        for (var i = 0; i < stations.Count; i++)
        {
            var station = stations[i];
            if (!station.Active || station.Runtime.Destroyed) continue;
            var direct = station.Id == directStationId;
            if (!direct)
            {
                if (radius == 0) continue;
                var assets = world.StationAssets!.Get(station.DefinitionIndex);
                var reach = radius + assets.Radius;
                var offset = center - station.Position;
                if (offset.LengthSquared() > reach * reach) continue;
                var overlaps = false;
                foreach (var polygon in assets.Polygons)
                {
                    if (!Overlaps(polygon, Transform2D.Identity, offset, radius)) continue;
                    overlaps = true;
                    break;
                }
                if (!overlaps) continue;
            }
            var result = world.DamageSpaceStation(station.Id, damage, tick * SimulationTiming.DeltaSeconds);
            if (direct) shieldContact = result.ShieldContact;
        }
        return shieldContact;
    }

    private static bool Overlaps(Vector2[] polygon, Transform2D transform, Vector2 center, float radius)
    {
        transform.Origin -= center;
        var previous = transform * polygon[^1];
        foreach (var point in polygon)
        {
            var current = transform * point;
            if (Geometry2D.GetClosestPointToSegment(Vector2.Zero, previous, current).LengthSquared() <= radius * radius)
                return true;
            previous = current;
        }
        return Geometry2D.IsPointInPolygon(transform.AffineInverse().Origin, polygon);
    }
}
