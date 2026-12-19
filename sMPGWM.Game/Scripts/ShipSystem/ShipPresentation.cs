using System;
using Godot;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.ShipSystem;

/// <summary>Owns visual transforms and correction offsets. Camera policy belongs to PlayerController.</summary>
public sealed class ShipPresentation(ShipController ship)
{
    private static readonly StringName HoverParameter = new("hovered");
    private static readonly StringName HitAnimation = new("hit");
    private Node2D? _visuals;
    private Sprite2D? _sprite;
    private VfxSystem.ShieldFeedback? _shield;
    private bool? _weaponsEnabled;
    internal ShieldSoundState ShieldState { get; private set; }
    internal event Action<ShipController, ShieldSoundState, bool>? ShieldChanged;
    internal event Action<Vector2>? WeaponSystemsToggled;
    private AnimationPlayer? _hitFlash;
    internal Node2D Visuals => _visuals ??= ship.GetNode<Node2D>("ShipVisuals");
    internal Sprite2D Sprite => _sprite ??= Visuals.GetNode<Sprite2D>("Sprite2D");
    internal VfxSystem.ShieldFeedback Shield => _shield ??= Visuals.GetNode<VfxSystem.ShieldFeedback>("Shield");
    internal VfxSystem.TurretVisuals? Turrets { get; private set; }

    internal void InstallTurrets(WeaponSystem.MountedTurrets turrets) => Turrets = new(Visuals, turrets);
    private Vector2 _offset;
    private float _angleOffset;
    private bool _hiddenByCloak;
    private Color _defenseTint = Colors.White;

    internal void SetHovered(bool hovered)
    {
        if (GodotObject.IsInstanceValid(ship)) Sprite.SetInstanceShaderParameter(HoverParameter, hovered);
    }

    internal void FlashHit()
    {
        var animation = _hitFlash ??= Visuals.GetNode<AnimationPlayer>("HitFlash");
        if (animation.IsPlaying()) return;
        animation.Play(HitAnimation);
        animation.Advance(0);
    }

    internal void RefreshSystems(bool presentChanges)
    {
        var runtime = ship.ShipRuntime;
        presentChanges &= !_hiddenByCloak;
        if (runtime.IsInitialized && _weaponsEnabled != runtime.WeaponSystemsEnabled)
        {
            var toggled = _weaponsEnabled.HasValue && presentChanges && runtime.IsAlive;
            _weaponsEnabled = runtime.WeaponSystemsEnabled;
            if (toggled) WeaponSystemsToggled?.Invoke(Position);
        }

        var previous = ShieldState;
        ShieldState = GetShieldState(runtime);
        if (previous != ShieldState)
        {
            if (previous == ShieldSoundState.Up || ShieldState == ShieldSoundState.Up)
                Shield.SetOnline(ShieldState == ShieldSoundState.Up);
            ShieldChanged?.Invoke(ship, previous, presentChanges);
        }
        if (!runtime.IsAlive || runtime.IsCloaked) _shield?.Clear();
    }

    private static ShieldSoundState GetShieldState(ShipRuntime runtime)
    {
        if (!runtime.IsInitialized || !runtime.IsAlive || !runtime.InstalledShipConfiguration.HasShieldGenerator)
            return ShieldSoundState.Silent;
        if (runtime.AuthoritativeTick < runtime.ShieldDowntimeDeadline) return ShieldSoundState.Recharging;
        return runtime.ShieldProtectionAvailable ? ShieldSoundState.Up : ShieldSoundState.Down;
    }

    internal void RippleShield(Vector2 localPoint)
    {
        // The impact that drained the last charge still produces a ripple.
        if (ship.ShipRuntime.IsAlive && !ship.ShipRuntime.IsCloaked) Shield.Impact(localPoint);
    }

    internal void ShowDefenses(ShipController? observer)
    {
        var tint = ship.ShipRuntime.IsBlocking ? new Color(.6f, 1.25f, 1.6f) : Colors.White;
        _hiddenByCloak = !ship.LocallyControlled && !ship.ShipRuntime.IsVisibleTo(observer?.ShipRuntime);
        if (ship.ShipRuntime.IsCloaked) tint.A = _hiddenByCloak ? 0f : .4f;
        if (tint == _defenseTint) return;
        _defenseTint = tint;
        Visuals.Modulate = tint;
    }

    public Vector2 Position => Visuals.GlobalPosition;
    public float Rotation => Visuals.GlobalRotation;
    public byte MovementFlags { get; set; }
    public event Action<Vector2>? Presented;
    public event Action? Snapped;
    public void Present(Vector2 position, float rotation)
    {
        Visuals.GlobalPosition = position; Visuals.GlobalRotation = rotation;
        Presented?.Invoke(position);
    }
    public void Snap()
    {
        _offset = Vector2.Zero; _angleOffset = 0;
        MovementFlags = ship.AppliedMovementFlags;
        Present(ship.GlobalPosition, ship.GlobalRotation);
        Snapped?.Invoke();
    }
    public void CorrectFrom(Vector2 displayed, float angle)
    {
        _offset = displayed - ship.GlobalPosition;
        _angleOffset = Mathf.AngleDifference(ship.GlobalRotation, angle);
        if (_offset.Length() > 100) { Snap(); return; }
        Present(displayed, angle);
    }
    public void RenderLocal(double delta)
    {
        float decay = (float)Math.Exp(-delta / .08);
        _offset *= decay; _angleOffset *= decay;
        MovementFlags = ship.AppliedMovementFlags;
        Present(ship.GlobalPosition + _offset, ship.GlobalRotation + _angleOffset);
    }
}
