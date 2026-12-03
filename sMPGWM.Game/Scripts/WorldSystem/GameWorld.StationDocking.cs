using System;
using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    public event Action<ShipController, long, long>? StationPermissionExpired;

    public bool TryGetSpaceStation(long id, out SpaceStationInstance station) => _stationById.TryGetValue(id, out station!);

    private bool CanDock(ShipController ship) => AuthoritativeItems && ship.ShipRuntime.IsAlive &&
        Entities.TryGetValue(ship.EntityId, out var current) && ReferenceEquals(ship, current) &&
        ship.ControllingPlayer is { } owner && ReferenceEquals(owner.ControlledShip, ship);

    public StationDockingResult RequestLandingPermission(ShipController ship, long stationId, long tick)
    {
        if (tick < 0 || tick > long.MaxValue - StationDockingRules.PermissionDurationTicks || !CanDock(ship))
            return StationDockingResult.InvalidState;
        ExpireStationPermission(ship, tick);
        if (ship.Docking.ControlsLocked || !TryGetSpaceStation(stationId, out var station) || station.Runtime.Destroyed)
            return StationDockingResult.InvalidState;
        if (ship.GlobalPosition.DistanceSquaredTo(station.Position) > StationDockingRules.CommunicationsRadius * StationDockingRules.CommunicationsRadius)
            return StationDockingResult.TooFarAway;
        if (ship.Docking.StationId == stationId) return StationDockingResult.Granted;
        for (var hub = 0; hub < station.Runtime.Definition.HubPoints.Count; hub++)
        {
            var occupied = false;
            foreach (var other in Ships)
            {
                ExpireStationPermission(other, tick);
                if (other != ship && other.Docking.StationId == stationId && other.Docking.HubIndex == hub)
                { occupied = true; break; }
            }
            if (occupied) continue;
            ship.InstallDockingState(new(checked(ship.Docking.Revision + 1), checked(ship.Docking.ReservationId + 1), stationId, hub,
                StationDockingPhase.Undocked, checked(tick + StationDockingRules.PermissionDurationTicks), 0,
                Vector2.Zero, ship.ControllingPlayer!.ControlGeneration), station);
            return StationDockingResult.Granted;
        }
        return StationDockingResult.NoFreeHubs;
    }

    public StationDockingResult TryLand(ShipController ship, long tick)
    {
        if (tick < 0 || !CanDock(ship)) return StationDockingResult.InvalidState;
        ExpireStationPermission(ship, tick);
        var state = ship.Docking;
        if (!state.HasPermission || state.ControlGeneration != ship.ControllingPlayer!.ControlGeneration ||
            !TryGetSpaceStation(state.StationId, out var station) || station.Runtime.Destroyed)
            return StationDockingResult.InvalidState;
        if (state.ControlsLocked) return StationDockingResult.Landed;
        var point = station.Position + station.Runtime.Definition.HubPoints[state.HubIndex];
        if (ship.GlobalPosition.DistanceSquaredTo(point) > StationDockingRules.LandingRadius * StationDockingRules.LandingRadius)
            return StationDockingResult.OutsideHub;
        ship.InstallDockingState(state with { Revision = checked(state.Revision + 1), Phase = StationDockingPhase.Landing,
            LandingStartTick = tick, LandingStartPosition = ship.GlobalPosition }, station);
        return StationDockingResult.Landed;
    }

    public StationDockingResult TryLiftOff(ShipController ship)
    {
        if (!CanDock(ship) || !ship.Docking.IsDocked) return StationDockingResult.InvalidState;
        ship.ReleaseStationDocking();
        ship.ShipRuntime.RefillShieldAfterLiftoff();
        return StationDockingResult.LiftedOff;
    }

    public bool ValidateDockingState(ShipController ship, StationDockingState state)
    {
        if (!state.IsValid || state.Revision < ship.Docking.Revision ||
            state.Revision == ship.Docking.Revision && state != ship.Docking) return false;
        if (!state.HasPermission) return true;
        return ship.ShipRuntime.IsAlive && TryGetSpaceStation(state.StationId, out var station) && !station.Runtime.Destroyed &&
            state.HubIndex < station.Runtime.Definition.HubPoints.Count &&
            ship.ControllingPlayer?.ControlGeneration == state.ControlGeneration;
    }

    public bool ApplyDockingState(ShipController ship, StationDockingState state)
    {
        if (!ValidateDockingState(ship, state)) return false;
        ship.InstallDockingState(state, state.HasPermission ? _stationById[state.StationId] : null);
        return true;
    }

    private void ExpireStationPermission(ShipController ship, long tick)
    {
        var state = ship.Docking;
        if (!state.HasPermission || state.ControlsLocked || tick < state.PermissionExpiresTick) return;
        ship.ReleaseStationDocking();
        StationPermissionExpired?.Invoke(ship, state.StationId, state.ReservationId);
    }

    public void StepStationDocking(SimulationStep step)
    {
        if (!AuthoritativeItems) return;
        foreach (var ship in Ships)
        {
            var state = ship.Docking;
            if (!state.HasPermission) continue;
            if (!ship.ShipRuntime.IsAlive || ship.ControllingPlayer?.ControlGeneration != state.ControlGeneration ||
                !TryGetSpaceStation(state.StationId, out var station) || station.Runtime.Destroyed)
            { ship.ReleaseStationDocking(); continue; }
            ExpireStationPermission(ship, step.Tick);
            if (!state.ControlsLocked) continue;
            var point = station.Position + station.Runtime.Definition.HubPoints[state.HubIndex];
            if (state.Phase == StationDockingPhase.Landing)
            {
                var elapsed = Math.Clamp((step.Tick - state.LandingStartTick) / (float)StationDockingRules.LandingDurationTicks, 0, 1);
                var smooth = elapsed * elapsed * (3 - 2 * elapsed);
                ship.GlobalPosition = state.LandingStartPosition.Lerp(point, smooth);
                if (elapsed >= 1) ship.InstallDockingState(state with
                    { Revision = checked(state.Revision + 1), Phase = StationDockingPhase.Docked }, station);
            }
            else ship.GlobalPosition = point;
            ship.Velocity = Vector2.Zero;
            ship.ClearInput();
        }
    }

    private bool StationHasDockedShips(long stationId)
    {
        foreach (var ship in Ships)
            if (ship.Docking.StationId == stationId && ship.Docking.ControlsLocked) return true;
        return false;
    }

    private void ReleaseStationShips(long stationId)
    {
        foreach (var ship in Ships)
            if (ship.Docking.StationId == stationId) ship.ReleaseStationDocking();
    }
}
