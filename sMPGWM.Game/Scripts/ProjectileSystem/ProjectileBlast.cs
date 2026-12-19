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
        Span<ShipController> recipients, out int survivors, long attackerAccountId = 0)
    {
        survivors = 0;
        if (!world.AuthoritativeItems) return false;
        bool Allows(ShipController ship, TargetCategories categories) => ship.ShipRuntime.IsAlive &&
            categories.Allows(factionId, ship.ShipRuntime.FactionId, ship.EntityId == shooterId);

        var time = tick * SimulationTiming.DeltaSeconds;
        var shieldContact = false;
        var count = 0;
        if (radius == 0)
        {
            if (directStationId > 0)
                return damage.Damage > 0 && world.TryGetSpaceStation(directStationId, out var target) &&
                    targets.Allows(factionId, target.Definition.FactionId, false) &&
                    world.DamageSpaceStation(directStationId, damage, time, attackerAccountId).ShieldContact;
            if (directShip == null || !world.Entities.TryGetValue(directShip.EntityId, out var current) ||
                !ReferenceEquals(current, directShip) || !Allows(directShip, targets)) return false;
            recipients[count++] = directShip;
        }
        else
        {
            var extent = Vector2.One * radius;
            var bounds = new Rect2(center - extent, extent * 2);
            foreach (var ship in world.Ships)
            {
                var direct = ReferenceEquals(ship, directShip);
                if (!Allows(ship, direct ? targets : affectedTargets)) continue;
                if (!direct)
                {
                    var assets = ShipPreparation.Get(ship.Definition.Presentation);
                    var transform = ship.GlobalTransform;
                    if (!bounds.Intersects(transform * assets.ColliderBounds, true) ||
                        !Overlaps(assets.Collider, transform, center, radius)) continue;
                }
                recipients[count++] = ship;
            }
        }

        for (var i = 0; i < count; i++)
        {
            var ship = recipients[i];
            var runtime = ship.ShipRuntime;
            if (damage.Damage > 0)
            {
                var result = runtime.ResolveDamage(damage, tick);
                if (ReferenceEquals(ship, directShip)) shieldContact = result.ShieldContact;
            }
            if (runtime.IsAlive) recipients[survivors++] = ship;
        }
        recipients[survivors..count].Clear();

        if (radius == 0 || damage.Damage == 0) return shieldContact;
        var stations = world.SpaceStations;
        for (var i = 0; i < stations.Count; i++)
        {
            var station = stations[i];
            if (!station.Active || station.Runtime.Destroyed) continue;
            var direct = station.Id == directStationId;
            if (!(direct ? targets : affectedTargets).Allows(factionId, station.Definition.FactionId, false)) continue;
            if (!direct)
            {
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
            var result = world.DamageSpaceStation(station.Id, damage, time, attackerAccountId);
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
