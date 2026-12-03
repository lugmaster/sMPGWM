using Godot;

namespace sMPGWM.Scripts.SpaceStationSystem;

public readonly record struct StationDockingState(long Revision, long ReservationId, long StationId, int HubIndex,
    StationDockingPhase Phase, long PermissionExpiresTick, long LandingStartTick, Vector2 LandingStartPosition,
    long ControlGeneration)
{
    public static StationDockingState Empty => default;
    public bool HasPermission => StationId > 0;
    public bool ControlsLocked => Phase is StationDockingPhase.Landing or StationDockingPhase.Docked;
    public bool IsDocked => Phase == StationDockingPhase.Docked;
    public bool IsValid => Revision >= 0 && Revision < long.MaxValue && ReservationId >= 0 && ReservationId < long.MaxValue &&
        StationId >= 0 && StationId < long.MaxValue && HubIndex >= 0 && ControlGeneration >= 0 &&
        PermissionExpiresTick >= 0 && LandingStartTick >= 0 && LandingStartPosition.IsFinite() &&
        Phase is >= StationDockingPhase.Undocked and <= StationDockingPhase.Docked &&
        (HasPermission ? ReservationId > 0 && Revision > 0 && PermissionExpiresTick > 0 :
            Phase == StationDockingPhase.Undocked && HubIndex == 0 && PermissionExpiresTick == 0 &&
            LandingStartTick == 0 && LandingStartPosition == Vector2.Zero && ControlGeneration == 0);
}
