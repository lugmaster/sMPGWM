using Godot;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.GamePlaySystem;

public sealed class HostileShipAgent(Vector2 origin)
{
    private Vector2 _destination = origin + new Vector2(240, 0);
    private int _waypoint;

    public void Step(ShipController ship, GameWorld world)
    {
        ShipController? target = null;
        var nearest = 700f * 700f;
        foreach (var player in world.Participants)
        {
            var candidate = player.ControlledShip;
            if (candidate == null || !candidate.Runtime.IsAlive || candidate.Runtime.FactionId == ship.Runtime.FactionId ||
                candidate.GlobalPosition.DistanceSquaredTo(origin) > 1000f * 1000f) continue;
            var distance = candidate.GlobalPosition.DistanceSquaredTo(ship.GlobalPosition);
            if (distance >= nearest) continue;
            nearest = distance;
            target = candidate;
        }
        if (target == null && ship.GlobalPosition.DistanceSquaredTo(_destination) < 60f * 60f)
        {
            _waypoint = (_waypoint + 1) % 4;
            _destination = origin + Vector2.FromAngle(_waypoint * Mathf.Pi / 2) * 240;
        }
        var offset = (target?.GlobalPosition ?? _destination) - ship.GlobalPosition;
        var aim = offset.Angle();
        var distanceToGoal = offset.Length();
        var speed = ship.Velocity.Length();
        var friction = (float)(0.15d / (1d + ship.MovementConfiguration.Mass * 0.95d));
        var brakingDistance = MovementSystem.MovementPhysics.ComputeBrakeDistance(speed, friction, .005f, Mathf.Sqrt(5000));
        var brake = distanceToGoal <= brakingDistance + (target == null ? 30 : 260);
        var direction = brake ? Vector2.Zero : offset.Normalized().Rotated(-ship.GlobalRotation);
        var aligned = Mathf.Abs(Mathf.Wrap(aim - ship.GlobalRotation, -Mathf.Pi, Mathf.Pi)) < .12f;
        ship.SetInput(new(direction, aim, true, false, brake, true,
            (byte)(target != null && aligned ? 1 : 0), ship.Equipment.Revision));
    }
}
