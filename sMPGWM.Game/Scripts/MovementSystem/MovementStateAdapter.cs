using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.MovementSystem;

internal static class MovementStateAdapter
{
    public static MovementSample Capture(int peer, PlayerSession owner, long arrival)
    {
        var ship = owner.ControlledShip!;
        return new(peer, ship.EntityId, owner.ControlGeneration, ship.DiscontinuityRevision,
            ship.GlobalPosition, ship.GlobalRotation, ship.Velocity, ship.InputState, arrival, ship.AppliedMovementFlags,
            ship.MovementConfigurationRevision, ship.MovementConfiguration, ship.MovementEnabled);
    }
    public static void Restore(ShipController ship, MovementSample sample)
    {
        if (!ship.Runtime.IsAlive && sample.ConfigurationRevision < ship.Runtime.ConfigurationRevision) return;
        ship.InstallMovementConfiguration(sample.ConfigurationRevision, sample.Configuration, sample.MovementEnabled);
        ship.Restore(sample.Position, sample.Rotation, sample.Velocity, sample.Input);
        ship.RestoreMovementMetadata(sample.Revision, ship.Runtime.IsAlive ? sample.AppliedFlags : (byte)0);
    }
}
