using System;
using Godot;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.ShipSystem;

/// <summary>Owns visual transforms and correction offsets. Camera policy belongs to PlayerController.</summary>
public sealed class ShipPresentation(ShipController ship)
{
    private static readonly StringName HoverParameter = new("hovered");
    private static readonly StringName HitFlashParameter = new("hit_flash");
    private static readonly StringName HitAnimation = new("hit");
    private Node2D? _visuals;
    private Sprite2D? _sprite;
    private ShieldFeedback? _shield;
    private bool? _weaponsEnabled;
    internal ShieldSoundState ShieldState { get; private set; }
    internal event Action<ShipController, ShieldSoundState, bool>? ShieldChanged;
    internal event Action<Vector2>? WeaponSystemsToggled;
    private AnimationPlayer? _hitFlash;
    private long _latestRippleRevision;
    private ulong _seenRippleRevisions;
    private readonly (long Tick, ShieldContact Contact)[] _pendingRipples = new (long, ShieldContact)[ShieldFeedback.RippleCapacity];
    private int _pendingRippleCount;
    internal Node2D Visuals => _visuals ??= ship.GetNode<Node2D>("ShipVisuals");
    internal Sprite2D Sprite => _sprite ??= Visuals.GetNode<Sprite2D>("Sprite2D");
    internal ShieldFeedback Shield => _shield ??= Visuals.GetNode<ShieldFeedback>("Shield");
    internal TurretVisuals? Turrets { get; private set; }
    internal EngineFeedback Engine { get; private set; } = null!;

    internal void InstallEngine() => Engine = new(Visuals, Sprite.Texture.GetSize(), ship.Definition);
    internal void InstallTurrets(WeaponSystem.MountedTurrets turrets) => Turrets = new(Visuals, turrets);

    private Vector2 _offset;
    private float _angleOffset;
    private bool _hiddenByCloak;
    private bool _hovered;
    private Color _defenseTint = Colors.White;
    private (FlightState State, ShipManeuver Maneuver)? _remoteFlight;
    public FlightState FlightState => _remoteFlight?.State ?? ship.FlightState;
    public ShipManeuver Maneuver => _remoteFlight?.Maneuver ??
        MovementPresentation.ResolveManeuver(ship.FlightState, ship.ShipInputState.Direction, ship.TurnDelta);

    internal void StopEngine() => Engine.Stop();

    internal void UpdateEngine(double delta)
    {
        if ((ship.ControllingPlayer == null && ship.Definition.Enemy == null) ||
            !ship.MovementEnabled || !ship.ShipRuntime.IsAlive ||
            ship.Docking.ControlsLocked || _hiddenByCloak)
        {
            StopEngine();
            return;
        }

        Engine.Update(FlightState, Maneuver, delta, ship.LocallyControlled);
    }

    internal void SetHovered(bool hovered)
    {
        if (_hovered == hovered || !GodotObject.IsInstanceValid(ship)) return;
        _hovered = hovered;
        Sprite.SetInstanceShaderParameter(HoverParameter, hovered);
    }

    internal void FlashHit()
    {
        if (ShieldState == ShieldSoundState.Up) return;
        var animation = _hitFlash ??= Visuals.GetNode<AnimationPlayer>("HitFlash");
        if (animation.IsPlaying()) return;
        animation.Play(HitAnimation);
        animation.Advance(0);
    }

    internal void ClearHitFlash()
    {
        if (_hitFlash == null) return;
        _hitFlash.Stop();
        Sprite.SetInstanceShaderParameter(HitFlashParameter, 0f);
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
            if (ShieldState == ShieldSoundState.Up) ClearHitFlash();
            if (previous == ShieldSoundState.Up || ShieldState == ShieldSoundState.Up)
                Shield.SetOnline(ShieldState == ShieldSoundState.Up);
            ShieldChanged?.Invoke(ship, previous, presentChanges);
        }
        Shield.SetBlocking(runtime.IsBlocking);
        if (!runtime.IsAlive || runtime.IsCloaked) _shield?.Clear();
    }

    private static ShieldSoundState GetShieldState(ShipRuntime runtime)
    {
        if (!runtime.IsInitialized || !runtime.IsAlive || !runtime.InstalledShipConfiguration.HasShieldGenerator)
            return ShieldSoundState.Silent;
        if (runtime.AuthoritativeTick < runtime.ShieldDowntimeDeadline) return ShieldSoundState.Recharging;
        return runtime.ShieldProtectionAvailable ? ShieldSoundState.Up : ShieldSoundState.Down;
    }

    internal void IgnoreShieldContactsThrough(long revision)
    {
        _pendingRippleCount = 0;
        _latestRippleRevision = revision;
        _seenRippleRevisions = ulong.MaxValue;
    }

    internal void QueueShieldContact(ShieldContact contact, bool baseline = false)
    {
        if (baseline) _pendingRippleCount = 0;
        if (contact.Revision == 0) return;
        if (_pendingRippleCount == _pendingRipples.Length)
        {
            _pendingRippleCount--;
            Array.Copy(_pendingRipples, 1, _pendingRipples, 0, _pendingRippleCount);
        }
        _pendingRipples[_pendingRippleCount++] = (ship.ShipRuntime.AuthoritativeTick, contact);
    }

    internal void AdvanceShieldContacts(double presentationTick)
    {
        var due = 0;
        while (due < _pendingRippleCount && _pendingRipples[due].Tick <= presentationTick)
            PresentShieldContact(_pendingRipples[due++].Contact);
        if (due == 0) return;
        _pendingRippleCount -= due;
        if (_pendingRippleCount > 0) Array.Copy(_pendingRipples, due, _pendingRipples, 0, _pendingRippleCount);
    }

    internal void PresentShieldContact(ShieldContact contact)
    {
        // A shot can arrive before the corresponding decloak confirmation.
        if (!ship.ShipRuntime.IsAlive || ship.ShipRuntime.IsCloaked) return;
        // A reliable update can precede older distinct shots in the same volley.
        if (contact.Revision > 0)
        {
            if (contact.Revision > _latestRippleRevision)
            {
                var advance = contact.Revision - _latestRippleRevision;
                _seenRippleRevisions = advance >= 64 ? 0 : _seenRippleRevisions << (int)advance;
                _latestRippleRevision = contact.Revision;
            }
            var age = _latestRippleRevision - contact.Revision;
            if (age >= 64) return;
            var bit = 1UL << (int)age;
            if ((_seenRippleRevisions & bit) != 0) return;
            _seenRippleRevisions |= bit;
        }
        RippleShield(contact.LocalPoint);
    }

    // The impact that drained the last charge still produces a ripple.
    internal void RippleShield(Vector2 localPoint) => Shield.Impact(localPoint);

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
    public event Action<Vector2>? Presented;
    public event Action? Snapped;
    internal void PresentRemote(in MovementSample sample)
    {
        var turnDelta = Mathf.AngleDifference(Rotation, sample.Rotation);
        _remoteFlight = (sample.FlightState, MovementPresentation.ResolveManeuver(sample.FlightState, sample.Input.Direction, turnDelta));
        Present(sample.Position, sample.Rotation);
    }

    public void Present(Vector2 position, float rotation)
    {
        Visuals.GlobalPosition = position; Visuals.GlobalRotation = rotation;
        Presented?.Invoke(position);
    }
    public void Snap()
    {
        _remoteFlight = null;
        _offset = Vector2.Zero; _angleOffset = 0;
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
        _remoteFlight = null;
        float decay = (float)Math.Exp(-delta / .08);
        _offset *= decay; _angleOffset *= decay;
        Present(ship.GlobalPosition + _offset, ship.GlobalRotation + _angleOffset);
    }
}
