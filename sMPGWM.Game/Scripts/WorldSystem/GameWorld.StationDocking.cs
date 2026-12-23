using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    public event Action<ShipController, long, long>? StationPermissionExpired;
    public event Action<int, long>? StationCeaseFire;
    internal event Action<ShipController>? ShipDockingChanged;
    private readonly Dictionary<(long Station, long Account), (int Hits, double LastHit)> _stationHits = new();

    public bool TryGetSpaceStation(long id, out SpaceStationInstance station) => _stationById.TryGetValue(id, out station!);

    private bool CanDock(ShipController ship) => AuthoritativeItems && ship.ShipRuntime.IsAlive &&
        Entities.TryGetValue(ship.EntityId, out var current) && ReferenceEquals(ship, current) &&
        ship.ControllingPlayer is { } owner && ReferenceEquals(owner.ControlledShip, ship);

    private void RecordStationHit(SpaceStationInstance station, long accountId, double time)
    {
        var key = (station.Id, accountId);
        _stationHits.TryGetValue(key, out var previous);
        var rules = station.Definition;
        if (previous.Hits > rules.ToleratedHits) return;
        var hits = time >= previous.LastHit + rules.HitResetTime / 1000 ? 1 : previous.Hits + 1;
        _stationHits[key] = (hits, time);
        if (hits <= rules.ToleratedHits) return;
        foreach (var owner in Participants)
        {
            if (owner.Account?.RuntimeId != accountId) continue;
            if (owner.ControlledShip is { } ship && ship.Docking.StationId == station.Id && !ship.Docking.IsDocked)
                ship.ReleaseStationDocking();
            StationCeaseFire?.Invoke(owner.ControllingPeerId, station.Id);
            break;
        }
    }

    private bool OwesLandingFine(ShipController ship, SpaceStationInstance station) =>
        ship.ControllingPlayer?.Account is { } account &&
        _stationHits.TryGetValue((station.Id, account.RuntimeId), out var record) && record.Hits > station.Definition.ToleratedHits;

    private StationDockingResult? CheckStationContact(ShipController ship, long stationId, out SpaceStationInstance station)
    {
        if (!TryGetSpaceStation(stationId, out station) || !station.Definition.HasHubs || station.Runtime.Destroyed || ship.Docking.ControlsLocked)
            return StationDockingResult.InvalidState;
        if (ship.ShipRuntime.WeaponSystemsEnabled) return StationDockingResult.WeaponsActive;
        if (ship.GlobalPosition.DistanceSquaredTo(station.Position) > StationDockingRules.CommunicationsRadius * StationDockingRules.CommunicationsRadius)
            return StationDockingResult.TooFarAway;
        return OwesLandingFine(ship, station) ? StationDockingResult.FineDue : null;
    }

    public StationDockingResult PayLandingFine(ShipController ship, long stationId)
    {
        if (!CanDock(ship) || ship.ControllingPlayer?.Account is not { } account) return StationDockingResult.InvalidState;
        var status = CheckStationContact(ship, stationId, out var station);
        if (status != StationDockingResult.FineDue) return status ?? StationDockingResult.InvalidState;
        var fine = station.Definition.LandingFine;
        if (account.Balance < fine) return StationDockingResult.InsufficientFunds;
        if (account.Revision >= long.MaxValue - 1 || !EconomyTransaction.TryBegin(ItemStore, out var transaction))
            return StationDockingResult.InvalidState;
        try
        {
            if (!transaction.TryInstall(null, new PreparedAccountChange(account, account.Balance - fine)))
                return StationDockingResult.InvalidState;
            _stationHits.Remove((stationId, account.RuntimeId));
            transaction.Notify(static wallet => wallet.Publish(), account);
            if (transaction.PublicationError != null) Log.Error("Landing fine notification failed.", transaction.PublicationError);
            return StationDockingResult.FinePaid;
        }
        finally { transaction.Dispose(); }
    }

    public StationDockingResult RequestLandingPermission(ShipController ship, long stationId, long tick)
    {
        if (tick < 0 || tick > long.MaxValue - StationDockingRules.PermissionDurationTicks || !CanDock(ship))
            return StationDockingResult.InvalidState;
        ExpireStationPermission(ship, tick);
        if (CheckStationContact(ship, stationId, out var station) is { } denial) return denial;
        if (ship.Docking.StationId == stationId) return StationDockingResult.Granted;
        for (var hub = 0; hub < station.Definition.Presentation.HubPoints.Count; hub++)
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
        if (ship.ShipRuntime.WeaponSystemsEnabled) return StationDockingResult.WeaponsActive;
        if (OwesLandingFine(ship, station)) return StationDockingResult.FineDue;
        var point = station.GetHubPosition(state.HubIndex);
        if (ship.GlobalPosition.DistanceSquaredTo(point) > StationDockingRules.LandingRadius * StationDockingRules.LandingRadius)
            return StationDockingResult.OutsideHub;
        ship.ShipRuntime.Decloak(tick);
        ship.ShipRuntime.StopShieldBlock();
        ship.InstallDockingState(state with { Revision = checked(state.Revision + 1), Phase = StationDockingPhase.Landing,
            LandingStartTick = tick, LandingStartPosition = ship.GlobalPosition }, station);
        return StationDockingResult.Landed;
    }

    public StationDockingResult TryLiftOff(ShipController ship)
    {
        if (!CanDock(ship) || !ship.Docking.IsDocked) return StationDockingResult.InvalidState;
        ship.ReleaseStationDocking();
        ship.ShipRuntime.RefillShieldAfterLiftoff();
        ShipDockingChanged?.Invoke(ship);
        return StationDockingResult.LiftedOff;
    }

    public bool ValidateDockingState(ShipController ship, StationDockingState state)
    {
        if (!state.IsValid || state.Revision < ship.Docking.Revision ||
            state.Revision == ship.Docking.Revision && state != ship.Docking) return false;
        if (!state.HasPermission) return true;
        return ship.ShipRuntime.IsAlive && TryGetSpaceStation(state.StationId, out var station) && !station.Runtime.Destroyed &&
            (state.IsDocked || !OwesLandingFine(ship, station)) &&
            state.HubIndex < station.Definition.Presentation.HubPoints.Count &&
            ship.ControllingPlayer?.ControlGeneration == state.ControlGeneration;
    }

    public bool ApplyDockingState(ShipController ship, StationDockingState state, bool presentTransition)
    {
        if (!ValidateDockingState(ship, state)) return false;
        var wasDocked = ship.Docking.IsDocked;
        ship.InstallDockingState(state, state.HasPermission ? _stationById[state.StationId] : null);
        if (presentTransition && wasDocked != state.IsDocked) ShipDockingChanged?.Invoke(ship);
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
            var point = station.GetHubPosition(state.HubIndex);
            if (state.Phase == StationDockingPhase.Landing)
            {
                var elapsed = Math.Clamp((step.Tick - state.LandingStartTick) / (float)StationDockingRules.LandingDurationTicks, 0, 1);
                var smooth = elapsed * elapsed * (3 - 2 * elapsed);
                ship.GlobalPosition = state.LandingStartPosition.Lerp(point, smooth);
                if (elapsed >= 1)
                {
                    ship.InstallDockingState(state with
                        { Revision = checked(state.Revision + 1), Phase = StationDockingPhase.Docked }, station);
                    ShipDockingChanged?.Invoke(ship);
                }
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
