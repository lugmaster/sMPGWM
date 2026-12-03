using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime
{
    private SpaceStationRuntime? _dockingStation;
    public bool DockingControlsLocked { get; private set; }
    public bool StationDocked { get; private set; }
    public bool StationProtectionAvailable => StationDocked && _dockingStation is
        { Destroyed: false, Shield: > 0, ShieldDowntimeRemaining: <= 0 };

    internal void SetStationDocking(bool controlsLocked, bool docked, SpaceStationRuntime? station)
    {
        DockingControlsLocked = controlsLocked;
        StationDocked = docked;
        _dockingStation = station;
    }

    internal void RefillShieldAfterLiftoff()
    {
        _shieldSystem.Install(ResolvedShipStats.ShieldCapacity, 0);
        Revision = checked(Revision + 1);
        PublishChanges();
    }
}
