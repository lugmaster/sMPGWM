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
                    if (_authoritativeEquipment) _runtime?.ShutDownTools();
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
    internal float BrakingDistance => MovementPhysics.ComputeBrakeDistance(Velocity.Length(), _brakingFactor);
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
    }
    private ShipInputState _input;
    public byte AppliedMovementFlags { get; private set; }
    public byte PresentedMovementFlags { get => ShipPresentation.MovementFlags; set => ShipPresentation.MovementFlags = value; }
    private ShipPresentation? _presentation;
    public ShipPresentation ShipPresentation => _presentation ??= new(this);
    private CollisionPolygon2D? _collisionPolygon;
    internal CollisionPolygon2D CollisionPolygon => _collisionPolygon ??= GetNode<CollisionPolygon2D>("CollisionPolygon2D");
    internal void RestoreMovementMetadata(long revision, byte flags)
    { DiscontinuityRevision = revision; AppliedMovementFlags = flags; }
    public ShipInputState ShipInputState => _input;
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
        AppliedMovementFlags = 0;
        _input = new ShipInputState { AutomaticBraking = state.AutomaticBraking };
        ShipPresentation.Snap();
    }
    public void Restore(Vector2 position, float rotation, Vector2 velocity, ShipInputState input)
    {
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
        if (ShipRuntime.LastHitRevision > _presentedHitRevision)
        {
            _presentedHitRevision = ShipRuntime.LastHitRevision;
            if (!_suppressDamageEffects) ShipPresentation.FlashHit();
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
        AppliedMovementFlags = 0;
        PresentedMovementFlags = 0;
        ShipPresentation.Snap();
        RefreshMovementConfiguration();
    }
    public void ClearInput() => _input = new(Vector2.Zero, 0, false, false, false, _input.AutomaticBraking);
    public void Teleport(Vector2 position, float rotation, Vector2 velocity)
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Teleporting ship: entity={EntityId}, destination={position}, rotation={rotation}.");
        GlobalPosition = position; GlobalRotation = rotation; Velocity = velocity;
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
            AppliedMovementFlags = 0;
            PresentedMovementFlags = 0;
            return;
        }
        if (!ShipRuntime.IsAlive)
        {
            OnRuntimeChanged();
            return;
        }
        var previousRotation = GlobalRotation;
        if (MovementEnabled)
        {
            var stats = MovementConfiguration;
            if (_input.HasAim)
                GlobalRotation = MovementPhysics.RotationStep(GlobalRotation, _input.AimAngle,
                    _rotationSpeed, (float)delta);
            Velocity = MovementPhysics.MovementStep(Velocity, _input.Brake ? Vector2.Zero : _input.Direction,
                GlobalTransform.X.Normalized(), GlobalTransform.Y.Normalized(),
                _input.Afterburner ? _afterBurnerAcceleration : _acceleration,
                _input.Afterburner ? stats.AfterBurnerSpeed : stats.Speed, _brakingFactor, (float)delta,
                _input.Brake || _input.AutomaticBraking);
        }
        bool thrust = MovementEnabled && !_input.Brake && _input.Direction.LengthSquared() > .01f;
        AppliedMovementFlags = (byte)((thrust ? 1 : 0) |
            (GlobalRotation != previousRotation ? 2 : 0) | (thrust && _input.Afterburner ? 4 : 0));
        PresentedMovementFlags = AppliedMovementFlags;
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
    }
}
