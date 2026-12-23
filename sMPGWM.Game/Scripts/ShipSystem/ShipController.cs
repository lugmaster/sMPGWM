using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using sMPGWM.Scripts.StatSystem;
using System;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.ShipSystem;
public partial class ShipController : CharacterBody2D
{
    private static readonly ContextLogger Log = new(nameof(ShipController));

    private object? _owner;
    private bool _released;
    internal event Action<ShipController>? Releasing;
    internal event Action<ShipController>? Destroyed;
    internal GamePlaySystem.HostileShipAgent? Agent
    {
        get => _owner as GamePlaySystem.HostileShipAgent;
        set
        {
            if (value == null)
            {
                if (_owner is GamePlaySystem.HostileShipAgent) _owner = null;
                return;
            }
            _owner = value;
        }
    }
    internal PlayerSession? ControllingPlayer
    {
        get => _owner as PlayerSession;
        set
        {
            if (value == null)
            {
                if (_owner is PlayerSession)
                {
                    SelectedTools = ToolSystem.ToolSelection.None;
                    if (_authoritativeEquipment)
                    {
                        _runtime?.StopShieldBlock();
                        _runtime?.ShutDownTools();
                    }
                    ReleaseStationDocking();
                    _owner = null;
                }
                return;
            }
            _owner = value;
        }
    }
    internal ToolSystem.ToolSelection SelectedTools { get; set; }
    public string EntityId { get; internal set; } = "";
    internal Guid ShipInstanceId { get; private set; } = Guid.NewGuid();
    private InventoryController? _entityInventory;
    public InventoryController InventoryController => _entityInventory ?? throw new InvalidOperationException("Ship inventory has not been configured.");
    private ShipRuntime? _runtime;
    public ShipRuntime ShipRuntime => _runtime ?? throw new InvalidOperationException("Ship runtime has not been configured.");
    private AbilitySystem.AbilitySet? _abilities;
    public AbilitySystem.AbilitySet AbilitySet => _abilities ??= new(this);
    private AbilitySystem.AbilitySelection? _abilitySelection;
    public AbilitySystem.AbilitySelection AbilitySelection => _abilitySelection ??= new(this);
    private ShipDefinition _data = null!;
    private float _rotationSpeed;
    private float _acceleration;
    private float _afterBurnerAcceleration;
    private float _brakingFactor;
    public ResolvedShipStats ResolvedShipStats => ShipRuntime.ResolvedShipStats;
    private WeaponSystem.ShipWeaponController? _weapons;
    public WeaponSystem.ShipWeaponController ShipWeaponController => _weapons ??= new(this);

    internal InventoryController CreateInventory() => _entityInventory ??= new InventoryController(EquipmentController.ItemStore);

    public override void _ExitTree() => ReleaseResources();

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete) ReleaseResources();
    }

    internal void ReleaseResources()
    {
        if (_released) return;
        _released = true;
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Releasing ship: entity={EntityId}.");
        try { Releasing?.Invoke(this); }
        finally
        {
            Releasing = null;
            Destroyed = null;
            try
            {
                Agent?.AssignShip(null);
                ControllingPlayer?.AssignShip(null);
            }
            finally
            {
                try { _entityInventory?.Dispose(); }
                finally
                {
                    try { ReleaseEquipment(); }
                    finally { _runtime?.Dispose(); }
                }
                Teleported = null;
            }
        }
    }
    public ShipDefinition Definition
    {
        get => _data;
        internal set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (_data != null) throw new InvalidOperationException("A ship definition cannot be reassigned.");
            _data = value;
            _runtime = new ShipRuntime(value);
            _runtime.Changed += OnRuntimeChanged;
        }
    }

    public MovementConfiguration MovementConfiguration { get; private set; }
    public bool MovementEnabled => MovementConfiguration.OperatingPermission;
    private float BrakingFactor => _brakingFactor * ShipRuntime.BlockAccelerationFactor;
    internal float ComputeBrakingDistance(float recedingSpeed = 0) =>
        MovementPhysics.ComputeBrakeDistance(Velocity.Length() - recedingSpeed, BrakingFactor);
    public long MovementConfigurationRevision { get; private set; }

    public void RefreshMovementConfiguration()
    {
        InstallMovementConfiguration(ShipRuntime.ConfigurationRevision, MovementSystem.MovementConfiguration.FromStats(ShipRuntime.ResolvedShipStats, ShipRuntime.InstalledShipConfiguration.HasEngine, ShipRuntime.MovementAvailable));
    }

    internal void InstallMovementConfiguration(long revision, MovementConfiguration configuration)
    {
        if (revision < MovementConfigurationRevision) return;
        if (revision < 0 || !configuration.IsValid) throw new ArgumentException("Invalid movement configuration.");
        var massClass = GameplayDefinitions.Current.MassClasses.Resolve(configuration.Mass);
        MovementConfiguration = configuration;
        MovementConfigurationRevision = revision;
        _rotationSpeed = configuration.RotationSpeed * massClass.RotationFactor;
        _acceleration = configuration.Acceleration * massClass.AccelerationFactor;
        _afterBurnerAcceleration = configuration.AfterBurnerAcceleration * massClass.AccelerationFactor;
        _brakingFactor = massClass.BrakingFactor;
        if (!MovementEnabled) ResetFlightState();
    }
    private ShipInputState _input;
    private (bool Thrusting, bool Afterburning) RequestedThrust =>
        MovementPhysics.ResolveThrust(_input, ShipRuntime.AllowsAfterburner);
    internal bool IsStationaryForMining => Velocity.IsZeroApprox() && TurnDelta == 0 &&
        (!MovementEnabled || !RequestedThrust.Thrusting &&
            (!_input.HasAim || Mathf.Abs(Mathf.AngleDifference(GlobalRotation, _input.AimAngle)) <= MovementPhysics.AimTolerance));
    public FlightState FlightState { get; private set; }
    internal float TurnDelta { get; private set; }
    internal byte BelowMaxSpeedTicks { get; private set; }
    private ShipPresentation? _presentation;
    public ShipPresentation ShipPresentation => _presentation ??= new(this);
    private CollisionPolygon2D? _collisionPolygon;
    internal CollisionPolygon2D CollisionPolygon => _collisionPolygon ??= GetNode<CollisionPolygon2D>("CollisionPolygon2D");
    internal void ResetFlightState()
    {
        FlightState = MovementPhysics.UnpoweredState(Velocity);
        TurnDelta = 0;
        BelowMaxSpeedTicks = 0;
    }
    public ShipInputState ShipInputState => _input;
    internal ShipInputState WeaponInput => _input.AlignBeforeFire &&
        Mathf.Abs(Mathf.AngleDifference(GlobalRotation, _input.AimAngle)) > MovementPhysics.AimTolerance
            ? _input with { FireMask = 0 }
            : _input;
    public long DiscontinuityRevision { get; private set; }
    public ShipMovementState CaptureMovementState() => new(_input.AutomaticBraking,
        DiscontinuityRevision, MovementConfigurationRevision, MovementConfiguration);

    public void RestoreMovementState(ShipMovementState state)
    {
        var expected = MovementSystem.MovementConfiguration.FromStats(ShipRuntime.ResolvedShipStats, ShipRuntime.InstalledShipConfiguration.HasEngine, ShipRuntime.MovementAvailable);
        if (!state.Configuration.IsValid || state.Configuration != expected || state.MovementEnabled != ShipRuntime.MovementAvailable || state.ConfigurationRevision != ShipRuntime.ConfigurationRevision ||
            state.DiscontinuityRevision < 0 || state.DiscontinuityRevision == long.MaxValue)
            throw new ArgumentException("Invalid restored movement state.");
        MovementConfigurationRevision = 0;
        InstallMovementConfiguration(state.ConfigurationRevision, state.Configuration);
        DiscontinuityRevision = state.DiscontinuityRevision;
        ResetFlightState();
        _input = new ShipInputState { AutomaticBraking = state.AutomaticBraking };
        ShipPresentation.Snap();
    }
    public void Restore(Vector2 position, float rotation, Vector2 velocity, ShipInputState input)
    {
        TurnDelta = 0;
        GlobalPosition = Docking.IsDocked ? DockedPosition : position;
        if (!Docking.IsDocked) GlobalRotation = rotation;
        Velocity = ShipRuntime.IsAlive && !Docking.ControlsLocked ? velocity : Vector2.Zero;
        if (ShipRuntime.IsAlive && !Docking.ControlsLocked) _input = input;
        else ClearInput();
    }
    public bool LocallyControlled { get; private set; }
    public event Action? Teleported;
    public Vector2 DisplayedPosition => ShipPresentation.Position;
    public void SetLocalControl(bool enabled)
    {
        LocallyControlled = enabled;
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Local control changed: entity={EntityId}, enabled={enabled}.");
        ClearInput();
    }
    public void SetInput(ShipInputState input)
    {
        if (ShipRuntime.IsAlive && !Docking.ControlsLocked) _input = input;
        else ClearInput();
    }
    private bool _explosionPlayed;
    private bool _suppressDamageEffects;
    private long _presentedHitRevision;
    private void OnRuntimeChanged()
    {
        RefreshDefensePresentation();
        _presentation?.RefreshSystems(!_suppressDamageEffects);
        var hitRevision = ShipRuntime.LastHitRevision;
        if (hitRevision != _presentedHitRevision || hitRevision == 0 && _explosionPlayed && ShipRuntime.IsAlive)
        {
            _presentedHitRevision = hitRevision;
            if (hitRevision == 0)
            {
                _latestShieldContact = default;
                _presentation?.IgnoreShieldContactsThrough(ShipRuntime.Revision);
                _presentation?.ClearHitFlash();
            }
            else if (!_suppressDamageEffects) ShipPresentation.FlashHit();
        }
        if (ShipRuntime.ConfigurationRevision > MovementConfigurationRevision) RefreshMovementConfiguration();
        if (ShipRuntime.IsAlive) { _explosionPlayed = false; return; }
        if (!_explosionPlayed)
        {
            _explosionPlayed = true;
            if (!_suppressDamageEffects) Destroyed?.Invoke(this);
        }
        ReleaseStationDocking();
        ClearInput();
        Velocity = Vector2.Zero;
        ResetFlightState();
        ShipPresentation.Snap();
        RefreshMovementConfiguration();
    }
    public void ClearInput() => _input = new(Vector2.Zero, 0, false, false, false, _input.AutomaticBraking);
    public void Teleport(Vector2 position, float rotation, Vector2 velocity)
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Teleporting ship: entity={EntityId}, destination={position}, rotation={rotation}.");
        GlobalPosition = position; GlobalRotation = rotation; Velocity = velocity;
        ResetFlightState();
        ResetKinematicTransform();
        checked { DiscontinuityRevision++; } Teleported?.Invoke();
    }
    // The session coordinator owns tick ordering; ships do not tick independently.
    public void Simulate(double delta)
    {
#if DEBUG
        if (Log.IsEnabled(LogLevel.Trace)) Log.Trace($"Movement step: entity={EntityId}, position={GlobalPosition}, velocity={Velocity}, delta={delta}.");
#endif
        if (Docking.ControlsLocked)
        {
            if (Docking.IsDocked) GlobalPosition = DockedPosition;
            ClearInput();
            Velocity = Vector2.Zero;
            ResetFlightState();
            return;
        }
        if (!ShipRuntime.IsAlive)
        {
            OnRuntimeChanged();
            return;
        }
        var thrust = MovementEnabled ? RequestedThrust : default;
        TurnDelta = 0;
        if (MovementEnabled)
        {
            var stats = MovementConfiguration;
            if (_input.HasAim)
            {
                var previous = GlobalRotation;
                var rotationSpeed = _rotationSpeed * ShipRuntime.BlockRotationFactor;
                var next = MovementPhysics.RotationStep(previous, _input.AimAngle, rotationSpeed, (float)delta);
                TurnDelta = next - previous;
                GlobalRotation = next;
            }
            Velocity = MovementPhysics.MovementStep(Velocity, _input.Brake ? Vector2.Zero : _input.Direction,
                GlobalTransform.X.Normalized(), GlobalTransform.Y.Normalized(),
                (thrust.Afterburning ? _afterBurnerAcceleration : _acceleration) * ShipRuntime.BlockAccelerationFactor,
                thrust.Afterburning ? stats.AfterBurnerSpeed : stats.Speed, BrakingFactor, (float)delta,
                _input.Brake || _input.AutomaticBraking);
        }
        // Explicit displacement makes historical steps independent of the engine callback delta.
        var motion = Velocity * (float)delta;
        for (int slide = 0; slide < 4 && motion.LengthSquared() > 0.0000001f; slide++)
        {
            using var collision = MoveAndCollide(motion);
            if (collision == null) break;
            var normal = collision.GetNormal();
            motion = collision.GetRemainder().Slide(normal);
            if (Velocity.Dot(normal) < 0) Velocity = Velocity.Slide(normal);
        }
        (FlightState, BelowMaxSpeedTicks) = MovementPhysics.AdvanceFlightState(
            FlightState, BelowMaxSpeedTicks, thrust, Velocity, MovementConfiguration.Speed);
    }
}
