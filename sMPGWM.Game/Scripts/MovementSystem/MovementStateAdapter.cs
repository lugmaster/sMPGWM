using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.MovementSystem;

internal static class MovementStateAdapter
{
    public static MovementSample Capture(int peer, PlayerSession owner, long arrival) =>
        owner.ControlledShip!.CaptureMovementSyncState(peer, owner.ControlGeneration, arrival);

    public static void Restore(ShipController ship, MovementSample sample, bool discontinuity = false) =>
        ship.ApplyMovementSyncState(sample, discontinuity);
}
