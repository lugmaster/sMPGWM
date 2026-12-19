using System;
using Godot;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.ProjectileSystem;

internal readonly record struct ProjectileTarget(string? ShipId, long StationId, long DiscontinuityRevision)
{
    internal bool IsValid => ShipId == null
        ? StationId is >= 0 and < long.MaxValue && DiscontinuityRevision == 0
        : StationId == 0 && Guid.TryParseExact(ShipId, "N", out _) && DiscontinuityRevision is >= 0 and < long.MaxValue;

    internal static ProjectileTarget Select(GameWorld world, ShipController shooter, long selection, Func<int, string?>? resolveEntity,
        TargetCategories targets)
    {
        if (shooter.Agent is { } agent) return agent.GuidanceTarget;
        if (selection is > 0 and <= int.MaxValue && resolveEntity?.Invoke((int)selection) is { } id &&
            world.Entities.TryGetValue(id, out var ship) && targets.Allows(shooter.ShipRuntime, ship.ShipRuntime) &&
            ShipSensorController.CanScan(shooter, ship))
            return new(ship.EntityId, 0, ship.DiscontinuityRevision);
        if (selection is < 0 and > -long.MaxValue && world.TryGetSpaceStation(-selection, out var station) &&
            targets.Allows(shooter.ShipRuntime.FactionId, station.Definition.FactionId, false) &&
            world.IsSelectableSpaceStation(station) && ShipSensorController.CanScan(shooter, station.Position))
            return new(null, station.Id, 0);
        return default;
    }

    internal bool TryGetPosition(GameWorld world, string shooterId, int factionId, TargetCategories targets, out Vector2 position)
    {
        if (ShipId != null && world.Entities.TryGetValue(ShipId, out var ship) && ship.ShipRuntime.IsAlive &&
            ship.DiscontinuityRevision == DiscontinuityRevision &&
            targets.Allows(factionId, ship.ShipRuntime.FactionId, ShipId == shooterId) &&
            (!ship.ShipRuntime.IsCloaked || ShipId == shooterId ||
             ShipRuntime.RelationBetween(factionId, ship.ShipRuntime.FactionId) == ShipRelation.Allied))
        {
            position = ship.GlobalPosition;
            return true;
        }
        if (StationId > 0 && world.TryGetSpaceStation(StationId, out var station) && world.IsSelectableSpaceStation(station) &&
            targets.Allows(factionId, station.Definition.FactionId, false))
        {
            position = station.Position;
            return true;
        }
        position = default;
        return false;
    }
}
