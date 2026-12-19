using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.GamePlaySystem;

public sealed class HostileShipAgent : IDisposable
{
    private const int ReactionTicks = SimulationTiming.StepsPerSecond / 4;
    private readonly Queue<(long Tick, Vector2 Position)> _observations = new(ReactionTicks);
    private Guid _targetInstance;
    private Vector2? _aimPosition;
    private AgentAbilityController? _abilities;
    private Vector2 _origin;
    private Vector2 _destination;
    private int _waypoint;
    private bool _disposed;
    public ShipController? ControlledShip { get; private set; }
    internal ProjectileTarget GuidanceTarget { get; private set; }
    public int SquadId { get; private set; }
    internal event Action<HostileShipAgent>? BindingChanged;

    public HostileShipAgent(Vector2 origin)
        : this(new HostileShipAgentState(origin, origin + new Vector2(240, 0), 0)) { }

    public HostileShipAgent(HostileShipAgentState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.Origin.IsFinite() || !state.Destination.IsFinite() || state.Waypoint is < 0 or > 3 || state.SquadId < 0 ||
            state.Observations.Length > ReactionTicks || state.AimPosition is { } aim && !aim.IsFinite() ||
            (state.TargetInstance == Guid.Empty) != (state.Observations.Length == 0) ||
            state.TargetInstance == Guid.Empty && state.AimPosition.HasValue)
            throw new ArgumentException("Invalid hostile agent state.");
        _origin = state.Origin;
        _destination = state.Destination;
        _waypoint = state.Waypoint;
        _targetInstance = state.TargetInstance;
        _aimPosition = state.AimPosition;
        var previousTick = -1L;
        foreach (var observation in state.Observations)
        {
            if (observation.Tick <= previousTick || !observation.Position.IsFinite())
                throw new ArgumentException("Invalid hostile agent target history.");
            _observations.Enqueue(observation);
            previousTick = observation.Tick;
        }
        SquadId = state.SquadId;
    }

    public HostileShipAgentState CaptureState() => new(_origin, _destination, _waypoint)
    {
        SquadId = SquadId, TargetInstance = _targetInstance, AimPosition = _aimPosition, Observations = _observations.ToArray()
    };

    internal void AssignShip(ShipController? ship)
    {
        if (_disposed && ship != null) throw new ObjectDisposedException(nameof(HostileShipAgent));
        if (ship is { Definition.Enemy: null }) throw new ArgumentException("Agents require an enemy definition.", nameof(ship));
        if (ReferenceEquals(ship, ControlledShip)) return;
        if (ControlledShip is { } previous)
        {
            previous.ClearInput();
            previous.Agent = null;
            ResetAim();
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
        ResetAim();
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
    // Tests: sMPGWM.Tests.AgentAbilityControllerTests
    public void Step(GameWorld world)
        => StepInput(world, false, ControlledShip?.ShipRuntime.AuthoritativeTick ?? 0);

    public void Step(GameWorld world, AbilityRuntime abilities, long tick)
    {
        if (_disposed) return;
        var supporting = _abilities?.TrySupport(world, abilities, tick) == true;
        StepInput(world, supporting, tick);
    }

    private void StepInput(GameWorld world, bool supporting, long tick)
    {
        if (_disposed || !world.AuthoritativeItems || ControlledShip is not { } ship || !ship.ShipRuntime.IsAlive) return;
        ShipController? target = null;
        var nearest = 700f * 700f;
        var weapon = ship.Definition.Enemy!.Weapon;
        foreach (var player in world.Participants)
        {
            var candidate = player.ControlledShip;
            if (candidate == null || !candidate.ShipRuntime.IsAlive || candidate.ShipRuntime.IsCloaked ||
                !weapon.Targets.Allows(ship.ShipRuntime, candidate.ShipRuntime)) continue;
            if (candidate.GlobalPosition.DistanceSquaredTo(_origin) > 1000f * 1000f) continue;
            var distance = candidate.GlobalPosition.DistanceSquaredTo(ship.GlobalPosition);
            if (distance >= nearest) continue;
            nearest = distance;
            target = candidate;
        }
        if (target == null && ship.GlobalPosition.DistanceSquaredTo(_destination) < 60f * 60f)
        {
            _waypoint = (_waypoint + 1) % 4;
            _destination = _origin + Vector2.FromAngle(_waypoint * Mathf.Pi / 2) * 240;
        }
        var goal = target?.GlobalPosition ?? _destination;
        var offset = goal - ship.GlobalPosition;
        var aim = (TrackTarget(target, goal, tick) - ship.GlobalPosition).Angle();
        var distanceToGoal = offset.Length();
        var range = (float)weapon.Range;
        var brake = distanceToGoal <= ship.BrakingDistance + (target != null ? Mathf.Min(260, range * .5f) : 30);
        var desired = brake ? Vector2.Zero : offset.Normalized();
        var steered = MovementSystem.ShipLocalAvoidance.Steer(world, ship, desired);
        brake = brake && steered.LengthSquared() <= .01f;
        var direction = steered.Rotated(-ship.GlobalRotation);
        var aligned = Mathf.Abs(Mathf.Wrap(aim - ship.GlobalRotation, -Mathf.Pi, Mathf.Pi)) < .12f;
        var fire = !supporting && _aimPosition.HasValue && aligned && distanceToGoal <= range;
        GuidanceTarget = fire && target != null && weapon.Projectile?.Flight.Guidance != null
            ? new(target.EntityId, 0, target.DiscontinuityRevision) : default;
        ship.SetInput(new(direction, aim, true, false, brake, true,
            (byte)(fire ? 1 : 0)));
    }

    private Vector2 TrackTarget(ShipController? target, Vector2 goal, long tick)
    {
        var instance = target?.ShipInstanceId ?? Guid.Empty;
        if (_targetInstance != instance) ResetAim(instance);
        if (target == null) return goal;

        while (_observations.TryPeek(out var oldest) && tick - oldest.Tick >= ReactionTicks)
            _aimPosition = _observations.Dequeue().Position;
        _observations.Enqueue((tick, goal));
        return _aimPosition ?? _observations.Peek().Position;
    }

    private void ResetAim(Guid target = default)
    {
        _targetInstance = target;
        GuidanceTarget = default;
        _aimPosition = null;
        _observations.Clear();
    }
}
