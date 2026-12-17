using System;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.GamePlaySystem;

public sealed class HostileShipAgent : IDisposable
{
    private AgentAbilityController? _abilities;
    private Vector2 _origin;
    private Vector2 _destination;
    private int _waypoint;
    private AgentRadarContact? _radar;
    private bool _disposed;
    public ShipController? ControlledShip { get; private set; }
    public int SquadId { get; private set; }
    internal event Action<HostileShipAgent>? BindingChanged;

    public HostileShipAgent(Vector2 origin)
        : this(new HostileShipAgentState(origin, origin + new Vector2(240, 0), 0)) { }

    public HostileShipAgent(HostileShipAgentState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.Origin.IsFinite() || !state.Destination.IsFinite() || state.Waypoint is < 0 or > 3 || state.SquadId < 0)
            throw new ArgumentException("Invalid hostile agent state.");
        _origin = state.Origin;
        _destination = state.Destination;
        _waypoint = state.Waypoint;
        _radar = state.RadarContact;
        SquadId = state.SquadId;
    }

    public HostileShipAgentState CaptureState() => new(_origin, _destination, _waypoint) { SquadId = SquadId, RadarContact = _radar };

    internal void AssignShip(ShipController? ship)
    {
        if (_disposed && ship != null) throw new ObjectDisposedException(nameof(HostileShipAgent));
        if (ship is { Definition.Enemy: null }) throw new ArgumentException("Agents require an enemy definition.", nameof(ship));
        if (ReferenceEquals(ship, ControlledShip)) return;
        if (ControlledShip is { } previous)
        {
            previous.ClearInput();
            previous.Agent = null;
        }
        ControlledShip = ship;
        _abilities = ship == null ? null : new AgentAbilityController(ship);
        if (ship != null)
        {
            ship.SetLocalControl(false);
            ship.Agent = this;
        }
        BindingChanged?.Invoke(this);
    }

    internal void Recycle(Vector2 origin, int squadId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _origin = origin;
        _destination = origin + new Vector2(240, 0);
        _waypoint = 0;
        _radar = null;
        SquadId = squadId;
        BindingChanged?.Invoke(this);
    }

    public void Dispose()
    {
        if (_disposed) return;
        AssignShip(null);
        _disposed = true;
        BindingChanged = null;
    }

    // TEST-SUPPORT: HOSTILE-AGENT-MOVEMENT-STEP-1
    // Tests: sMPGWM.Tests.ShipSystem.EnemySpawningTests
    public void Step(GameWorld world)
        => StepInput(world, false);

    public void Step(GameWorld world, AbilityRuntime abilities, long tick)
    {
        if (_disposed) return;
        var supporting = _abilities?.TrySupport(world, abilities, tick) == true;
        StepInput(world, supporting);
    }

    private void StepInput(GameWorld world, bool supporting)
    {
        if (_disposed || !world.AuthoritativeItems || ControlledShip is not { } ship || !ship.ShipRuntime.IsAlive) return;
        ShipController? target = null;
        ShipController? pingSource = null;
        var pingDistance = 700f * 700f;
        var nearest = 700f * 700f;
        var weapon = ship.Definition.Enemy!.Weapon;
        foreach (var player in world.Participants)
        {
            var candidate = player.ControlledShip;
            if (candidate == null || !candidate.ShipRuntime.IsAlive ||
                !weapon.Targets.Allows(ship.ShipRuntime, candidate.ShipRuntime)) continue;
            if (_radar?.Entity == candidate.EntityId && (!candidate.ShipRuntime.IsCloaked || Moving(candidate))) _radar = null;
            if (candidate.ShipRuntime.IsCloaked)
            {
                if (candidate.CloakPing is not { } ping || ping.Position.DistanceSquaredTo(_origin) > 1000f * 1000f) continue;
                var sampledDistance = ping.Position.DistanceSquaredTo(ship.GlobalPosition);
                if (sampledDistance >= pingDistance) continue;
                pingDistance = sampledDistance;
                pingSource = candidate;
                continue;
            }
            if (candidate.GlobalPosition.DistanceSquaredTo(_origin) > 1000f * 1000f) continue;
            var distance = candidate.GlobalPosition.DistanceSquaredTo(ship.GlobalPosition);
            if (distance >= nearest) continue;
            nearest = distance;
            target = candidate;
        }
        var blindFire = false;
        if (pingSource?.CloakPing is { } sample && !Moving(pingSource))
        {
            blindFire = _radar is { } last && last.Entity == pingSource.EntityId && last.Sample.Position == sample.Position &&
                (last.Sample.Tick == sample.Tick ? last.CanFire : sample.Tick - last.Sample.Tick == CloakRadarSample.Interval);
            _radar = new(pingSource.EntityId, sample, blindFire);
        }
        var aiming = target != null || pingSource != null;
        if (!aiming && ship.GlobalPosition.DistanceSquaredTo(_destination) < 60f * 60f)
        {
            _waypoint = (_waypoint + 1) % 4;
            _destination = _origin + Vector2.FromAngle(_waypoint * Mathf.Pi / 2) * 240;
        }
        var offset = (target?.GlobalPosition ?? pingSource?.CloakPing?.Position ?? _destination) - ship.GlobalPosition;
        var aim = offset.Angle();
        var distanceToGoal = offset.Length();
        var range = (float)weapon.Range;
        var brake = distanceToGoal <= ship.BrakingDistance + (aiming ? Mathf.Min(260, range * .5f) : 30);
        var desired = brake ? Vector2.Zero : offset.Normalized();
        var steered = MovementSystem.ShipLocalAvoidance.Steer(world, ship, desired);
        brake = brake && steered.LengthSquared() <= .01f;
        var direction = steered.Rotated(-ship.GlobalRotation);
        var aligned = Mathf.Abs(Mathf.Wrap(aim - ship.GlobalRotation, -Mathf.Pi, Mathf.Pi)) < .12f;
        ship.SetInput(new(direction, aim, true, false, brake, true,
            (byte)(!supporting && (target != null || blindFire) && aligned && distanceToGoal <= range ? 1 : 0)));
    }

    private static bool Moving(ShipController ship) =>
        !ship.Velocity.IsZeroApprox() || !ship.ShipInputState.Direction.IsZeroApprox();
}
