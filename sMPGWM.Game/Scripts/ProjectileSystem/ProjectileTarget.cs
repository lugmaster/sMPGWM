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

    internal static ProjectileTarget Select(GameWorld world, ShipController shooter, long selection, Func<int, string?>? resolveEntity)
    {
        if (selection is > 0 and <= int.MaxValue && resolveEntity?.Invoke((int)selection) is { } id &&
            world.Entities.TryGetValue(id, out var ship) && !shooter.ShipRuntime.IsAllyOf(ship.ShipRuntime) &&
            ShipSensorController.CanScan(shooter, ship))
            return new(ship.EntityId, 0, ship.DiscontinuityRevision);
        if (selection is < 0 and > -long.MaxValue && world.TryGetSpaceStation(-selection, out var station) &&
            world.IsSelectableSpaceStation(station) && ShipSensorController.CanScan(shooter, station.Position))
            return new(null, station.Id, 0);
        return default;
    }

    internal bool TryGetPosition(GameWorld world, int factionId, out Vector2 position)
    {
        if (ShipId != null && world.Entities.TryGetValue(ShipId, out var ship) && ship.ShipRuntime.IsAlive && !ship.ShipRuntime.IsCloaked &&
            ship.DiscontinuityRevision == DiscontinuityRevision && !ship.ShipRuntime.IsAlliedFaction(factionId))
        {
            position = ship.GlobalPosition;
            return true;
        }
        if (StationId > 0 && world.TryGetSpaceStation(StationId, out var station) && world.IsSelectableSpaceStation(station))
        {
            position = station.Position;
            return true;
        }
        position = default;
        return false;
    }
}
