using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.GamePlaySystem;

public sealed class HostileShipAgent : IDisposable
{
    private readonly Queue<(long Tick, Vector2 Position)> _observations = new(GameConfig.EnemyAimDelayTicks);
    private Guid _targetInstance;
    private (Guid Attacker, long Tick)? _damageAlert;
    private long? _detectionTick;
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
        var tracking = state.TargetInstance != Guid.Empty;
        var aimDelay = GameConfig.EnemyAimDelayTicks;
        if (!state.Origin.IsFinite() || !state.Destination.IsFinite() || state.Waypoint is < 0 or > 3 || state.SquadId < 0 ||
            state.DetectionTick < 0 || state.DetectionTick.HasValue != tracking ||
            state.DamageAlert is { } alert && (alert.Attacker == Guid.Empty || alert.Tick < 0) ||
            state.Observations.Length > aimDelay || (state.Observations.Length > 0) != (tracking && aimDelay > 0) ||
            state.AimPosition is { } aim && (!tracking || !aim.IsFinite()) ||
            tracking && aimDelay == 0 && !state.AimPosition.HasValue)
            throw new ArgumentException("Invalid hostile agent state.");
        _origin = state.Origin;
        _destination = state.Destination;
        _waypoint = state.Waypoint;
        _targetInstance = state.TargetInstance;
        _damageAlert = state.DamageAlert;
        _detectionTick = state.DetectionTick;
        _aimPosition = state.AimPosition;
        var previousTick = -1L;
        foreach (var observation in state.Observations)
        {
            if (observation.Tick <= previousTick || observation.Tick < _detectionTick || !observation.Position.IsFinite())
                throw new ArgumentException("Invalid hostile agent target history.");
            _observations.Enqueue(observation);
            previousTick = observation.Tick;
        }
        SquadId = state.SquadId;
    }

    public HostileShipAgentState CaptureState() => new(_origin, _destination, _waypoint)
    {
        SquadId = SquadId, TargetInstance = _targetInstance, DetectionTick = _detectionTick,
        DamageAlert = _damageAlert, AimPosition = _aimPosition, Observations = _observations.ToArray()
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
            previous.ShipRuntime.Attacked -= OnAttacked;
            previous.ShipRuntime.SetEnemyCombat(false);
            ResetTarget();
        }
        ControlledShip = ship;
        _abilities = ship == null ? null : new AgentAbilityController(ship);
        if (ship != null)
        {
            ship.SetLocalControl(false);
            ship.Agent = this;
            ship.ShipRuntime.Attacked += OnAttacked;
        }
        BindingChanged?.Invoke(this);
    }

    internal void Recycle(Vector2 origin, int squadId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _origin = origin;
        _destination = origin + new Vector2(240, 0);
        _waypoint = 0;
        ResetTarget();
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

    private void OnAttacked(Guid attacker, long tick) => _damageAlert = (attacker, tick);

    private void StepInput(GameWorld world, bool supporting, long tick)
    {
        if (_disposed || !world.AuthoritativeItems || ControlledShip is not { } ship || !ship.ShipRuntime.IsAlive) return;
        ShipController? target = null;
        var enemy = ship.Definition.Enemy!;
        var weapon = enemy.Weapon;
        var range = (float)weapon.Range;
        var position = ship.GlobalPosition;
        var nearest = float.PositiveInfinity;
        var attackerVisible = false;
        foreach (var player in world.Participants)
        {
            var candidate = player.ControlledShip;
            if (candidate == null || !candidate.ShipRuntime.IsAlive || candidate.ShipRuntime.IsCloaked ||
                !weapon.Targets.Allows(ship.ShipRuntime, candidate.ShipRuntime)) continue;
            var retaliating = _damageAlert is { } alert && candidate.ShipInstanceId == alert.Attacker &&
                tick - alert.Tick < GameConfig.EnemyDamageAlertTicks;
            attackerVisible |= retaliating;
            var distance = candidate.GlobalPosition.DistanceSquaredTo(position);
            var limit = candidate.ShipInstanceId == _targetInstance ? enemy.RetreatRange : enemy.EngagementRange;
            if (distance >= nearest || !retaliating && distance > limit * limit) continue;
            nearest = distance;
            target = candidate;
        }
        if (!attackerVisible) _damageAlert = null;
        if (target == null && position.DistanceSquaredTo(_destination) < 60f * 60f)
        {
            _waypoint = (_waypoint + 1) % 4;
            _destination = _origin + Vector2.FromAngle(_waypoint * Mathf.Pi / 2) * 240;
        }
        var goal = target?.GlobalPosition ?? _destination;
        var tracked = TrackTarget(target, goal, tick);
        var inCombat = _detectionTick is { } detected && tick - detected >= GameConfig.EnemyReactionTicks;
        ship.ShipRuntime.SetEnemyCombat(inCombat);
        var offset = (inCombat ? goal : _destination) - position;
        var hasAim = target == null || inCombat;
        var aim = hasAim ? (tracked - position).Angle() : ship.GlobalRotation;
        var distanceToGoal = offset.Length();
        var brake = distanceToGoal <= ship.BrakingDistance + (inCombat ? range * .75f : 30);
        var desired = brake ? Vector2.Zero : offset.Normalized();
        var steered = MovementSystem.ShipLocalAvoidance.Steer(world, ship, desired);
        brake = brake && steered.LengthSquared() <= .01f;
        var direction = steered.Rotated(-ship.GlobalRotation);
        var aligned = Mathf.Abs(Mathf.Wrap(aim - ship.GlobalRotation, -Mathf.Pi, Mathf.Pi)) < .12f;
        var fire = inCombat && !supporting && _aimPosition.HasValue && aligned && distanceToGoal <= range;
        GuidanceTarget = fire && target != null && weapon.Projectile?.Flight.Guidance != null
            ? new(target.EntityId, 0, target.DiscontinuityRevision) : default;
        ship.SetInput(new(direction, aim, hasAim, false, brake, true,
            (byte)(fire ? 1 : 0)));
    }

    private Vector2 TrackTarget(ShipController? target, Vector2 goal, long tick)
    {
        var instance = target?.ShipInstanceId ?? Guid.Empty;
        if (_targetInstance != instance) ResetTarget(instance);
        if (target == null) return goal;

        // Weapon hits arrive after the agent step. Start both delays at the hit, even across a restore.
        if (!_detectionTick.HasValue && _damageAlert is { } alert && alert.Attacker == instance)
            tick = alert.Tick;
        _detectionTick ??= tick;
        var delay = GameConfig.EnemyAimDelayTicks;
        if (delay == 0)
        {
            _aimPosition = goal;
            return goal;
        }
        while (_observations.TryPeek(out var oldest) && tick - oldest.Tick >= delay)
            _aimPosition = _observations.Dequeue().Position;
        _observations.Enqueue((tick, goal));
        return _aimPosition ?? _observations.Peek().Position;
    }

    private void ResetTarget(Guid target = default)
    {
        _targetInstance = target;
        // Switching players in a continuous fight only resets the aim history.
        if (target == Guid.Empty)
        {
            _detectionTick = null;
            _damageAlert = null;
        }
        GuidanceTarget = default;
        _aimPosition = null;
        _observations.Clear();
    }
}
