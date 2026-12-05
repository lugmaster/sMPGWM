using Godot;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Scripts.ShipSystem;

public partial class ShipController
{
    private SpaceStationInstance? _dockingStationInstance;
    public StationDockingState Docking { get; private set; }
    private Vector2 DockedPosition => _dockingStationInstance!.Position +
        _dockingStationInstance.Runtime.Definition.HubPoints[Docking.HubIndex];

    internal void InstallDockingState(StationDockingState state, SpaceStationInstance? station)
    {
        var relocated = state.IsDocked && (!Docking.IsDocked || Docking.StationId != state.StationId || Docking.HubIndex != state.HubIndex);
        Docking = state;
        _dockingStationInstance = station;
        ShipRuntime.SetStationDocking(state.ControlsLocked, state.IsDocked, station?.Runtime);
        if (!state.ControlsLocked) return;
        ClearInput();
        Velocity = Vector2.Zero;
        AppliedMovementFlags = 0;
        PresentedMovementFlags = 0;
        if (state.IsDocked && station != null)
        {
            GlobalPosition = station.Position + station.Runtime.Definition.HubPoints[state.HubIndex];
            if (relocated) ResetKinematicTransform();
        }
    }

    internal void ReleaseStationDocking()
    {
        if (!Docking.HasPermission) return;
        var state = new StationDockingState { Revision = checked(Docking.Revision + 1), ReservationId = Docking.ReservationId };
        InstallDockingState(state, null);
        ClearInput();
    }
}
