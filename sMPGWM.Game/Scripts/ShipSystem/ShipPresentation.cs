using System;
using Godot;

namespace sMPGWM.Scripts.ShipSystem;

/// <summary>Owns visual transforms and correction offsets. Camera policy belongs to PlayerController.</summary>
public sealed class ShipPresentation(ShipController ship)
{
    private static readonly StringName HoverParameter = new("hovered");
    private static readonly StringName HitAnimation = new("hit");
    private Node2D? _visuals;
    private Sprite2D? _sprite;
    private VfxSystem.ShieldFeedback? _shield;
    private bool _shieldOnline;
    private AnimationPlayer? _hitFlash;
    internal Node2D Visuals => _visuals ??= ship.GetNode<Node2D>("ShipVisuals");
    internal Sprite2D Sprite => _sprite ??= Visuals.GetNode<Sprite2D>("Sprite2D");
    internal VfxSystem.ShieldFeedback Shield => _shield ??= Visuals.GetNode<VfxSystem.ShieldFeedback>("Shield");
    internal VfxSystem.TurretVisuals? Turrets { get; private set; }

    internal void InstallTurrets(WeaponSystem.MountedTurrets turrets) => Turrets = new(Visuals, turrets);
    private Vector2 _offset;
    private float _angleOffset;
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

    internal void RefreshShield()
    {
        var runtime = ship.ShipRuntime;
        var online = runtime.ShieldProtectionAvailable;
        if (_shieldOnline != online)
        {
            _shieldOnline = online;
            Shield.SetOnline(online);
        }
        if (!runtime.IsAlive || runtime.IsCloaked) _shield?.Clear();
    }

    internal void RippleShield(Vector2 localPoint)
    {
        // The impact that drained the last charge still produces a ripple.
        if (ship.ShipRuntime.IsAlive && !ship.ShipRuntime.IsCloaked) Shield.Impact(localPoint);
    }

    internal void ShowDefenses(ShipController? observer)
    {
        var tint = ship.ShipRuntime.IsBlocking ? new Color(.6f, 1.25f, 1.6f) : Colors.White;
        if (ship.ShipRuntime.IsCloaked)
            tint.A = ship.LocallyControlled || ship.ShipRuntime.IsVisibleTo(observer?.ShipRuntime) ? .4f : 0f;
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
