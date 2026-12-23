using System;
using Godot;

namespace sMPGWM.Scripts.VfxSystem;

public sealed class VfxEffectPool
{
    private readonly VfxEffectInstance[] _effects;
    private readonly int[] _free;
    private readonly int[] _active;
    private readonly VfxEffectKind _kind;
    private readonly double _duration;
    private readonly int _frameCount;
    private readonly double _framesPerSecond;
    private int _freeCount;
    private int _highWater;
    private long _dropped;
    public int ActiveCount { get; private set; }
    public EffectPoolMetrics Metrics => new(_effects.Length, ActiveCount, _highWater, _dropped);
    internal event Action<Vector2>? Presented;

    public VfxEffectPool(Node parent, int capacity, VfxEffectKind kind, double duration,
        PreparedWeaponSprite? weapon = null, Texture2D? texture = null,
        ExplosionDefinition? explosion = null, string namePrefix = "Effect", int zIndex = 10,
        ToolPresentationProfile? toolProfile = null)
    {
        ArgumentNullException.ThrowIfNull(parent);
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (!double.IsFinite(duration) || duration <= 0) throw new ArgumentOutOfRangeException(nameof(duration));
        if (kind == VfxEffectKind.Explosion && (texture == null || explosion == null))
            throw new ArgumentException("Explosion pools require prepared texture and animation settings.");
        if (kind == VfxEffectKind.ToolBeam) ArgumentNullException.ThrowIfNull(toolProfile);
        if (kind is VfxEffectKind.Muzzle or VfxEffectKind.Tracer or VfxEffectKind.Projectile or VfxEffectKind.Impact)
            ArgumentNullException.ThrowIfNull(weapon);
        _kind = kind;
        _duration = duration;
        _frameCount = weapon?.Definition.FrameCount ?? explosion?.FrameCount ?? 0;
        _framesPerSecond = weapon?.Definition.FramesPerSecond ?? explosion?.FramesPerSecond ?? 0;
        _effects = new VfxEffectInstance[capacity];
        _free = new int[capacity];
        _active = new int[capacity];
        _freeCount = capacity;
        for (var i = 0; i < capacity; i++)
        {
            Node2D node = kind switch
            {
                VfxEffectKind.Shield => new ShieldFlash(),
                VfxEffectKind.Explosion => new Sprite2D
                {
                    Texture = texture, Hframes = explosion!.Columns, Vframes = explosion.Rows,
                    Scale = Vector2.One * explosion.Scale,
                    TextureFilter = CanvasItem.TextureFilterEnum.Nearest
                },
                VfxEffectKind.ToolBeam => toolProfile!.Beam.Instantiate<ToolBeamEffect>(),
                _ => weapon!.CreateSprite()
            };
            node.Name = namePrefix + i;
            node.Visible = false;
            node.ProcessMode = Node.ProcessModeEnum.Disabled;
            node.ZIndex = zIndex;
            parent.AddChild(node);
            if (kind == VfxEffectKind.ToolBeam) ((ToolBeamEffect)node).Initialize(toolProfile!);
            _effects[i] = new(node);
            _free[i] = capacity - i - 1;
        }
    }

    public VfxEffectInstance? Acquire(double startSeconds, double nowSeconds, bool local,
        Vector2 position, float angle, double? duration = null)
    {
        var lifetime = duration ?? _duration;
        if (!double.IsFinite(startSeconds) || !double.IsFinite(nowSeconds) ||
            !double.IsFinite(lifetime) || lifetime <= 0 || !position.IsFinite() || !float.IsFinite(angle) ||
            nowSeconds - startSeconds + 1e-9 >= lifetime) return null;
        if (_freeCount == 0) { _dropped++; return null; }
        var index = _free[--_freeCount];
        _active[ActiveCount++] = index;
        _highWater = Math.Max(_highWater, ActiveCount);
        var effect = _effects[index];
        effect.StartSeconds = startSeconds;
        effect.AnimationStartSeconds = startSeconds;
        effect.Duration = lifetime;
        effect.Local = local;
        effect.Owner = null;
        effect.Offset = Vector2.Zero;
        effect.Origin = position;
        effect.Endpoint = position;
        effect.Frame = -1;
        effect.Node.Transform = effect.InitialTransform;
        effect.Node.Modulate = Colors.White;
        effect.Node.SelfModulate = Colors.White;
        // A pooled beam needs its new stroke before the first refresh.
        if (effect.Beam != null) return effect;
        effect.Node.GlobalPosition = position;
        effect.Node.GlobalRotation = angle;
        Refresh(effect, nowSeconds);
        return effect;
    }

    public void Advance(double localSeconds, double remoteSeconds)
    {
        if (!double.IsFinite(localSeconds) || !double.IsFinite(remoteSeconds)) return;
        for (var i = 0; i < ActiveCount;)
        {
            var index = _active[i];
            var effect = _effects[index];
            var now = effect.Local ? localSeconds : remoteSeconds;
            if (now - effect.StartSeconds + 1e-9 >= effect.Duration)
            {
                ReleaseAt(i);
            }
            else { Refresh(effect, now); i++; }
        }
    }

    public void Refresh(VfxEffectInstance effect, double nowSeconds)
    {
        if (nowSeconds < effect.StartSeconds)
        {
            effect.Node.Visible = false;
            effect.Presented = false;
            return;
        }
        var age = Math.Max(0, nowSeconds - effect.StartSeconds);
        if (_kind == VfxEffectKind.Muzzle && GodotObject.IsInstanceValid(effect.Owner))
        {
            effect.Node.GlobalPosition = effect.Owner!.GlobalTransform * effect.Offset;
            effect.Node.GlobalRotation = effect.Owner.GlobalRotation;
        }
        else if (_kind is VfxEffectKind.Tracer or VfxEffectKind.Projectile)
            effect.Node.GlobalPosition = effect.Origin.Lerp(effect.Endpoint, (float)Math.Clamp(age / effect.Duration, 0, 1));
        if (_kind == VfxEffectKind.Shield)
            effect.Node.Modulate = new Color(1, 1, 1, (float)Math.Clamp(1 - age / effect.Duration, 0, 1));
        else if (_kind == VfxEffectKind.ToolBeam)
            effect.Beam!.SetPhase((float)Math.Clamp(age / effect.Duration, 0, 1));
        else if (_frameCount > 1)
        {
            var elapsedFrames = (long)((nowSeconds - effect.AnimationStartSeconds + 1e-9) * _framesPerSecond);
            var frame = _kind is VfxEffectKind.Projectile or VfxEffectKind.Tracer
                ? (int)(elapsedFrames % _frameCount)
                : (int)Math.Min(elapsedFrames, _frameCount - 1);
            if (effect.Frame != frame)
            {
                effect.Sprite!.Frame = frame;
                effect.Frame = frame;
            }
        }
        if (!effect.Presented)
        {
            effect.Node.Visible = true;
            effect.Presented = true;
            Presented?.Invoke(effect.Origin);
        }
    }

    private int ProjectileIndex(ulong item, long sequence)
    {
        for (var i = 0; i < ActiveCount; i++)
        {
            var effect = _effects[_active[i]];
            if (effect.ProjectileItem == item && effect.ProjectileSequence == sequence) return i;
        }
        return -1;
    }

    internal VfxEffectInstance? FindProjectile(ulong item, long sequence)
    {
        var index = ProjectileIndex(item, sequence);
        return index < 0 ? null : _effects[_active[index]];
    }

    internal void EndProjectile(ulong item, long sequence)
    {
        var index = ProjectileIndex(item, sequence);
        if (index >= 0) ReleaseAt(index);
    }

    internal void ReleaseOwnedBy(Node2D owner)
    {
        for (var i = ActiveCount - 1; i >= 0; i--)
            if (ReferenceEquals(_effects[_active[i]].Owner, owner)) ReleaseAt(i);
    }

    private void ReleaseAt(int i)
    {
        var index = _active[i];
        Release(_effects[index]);
        _active[i] = _active[--ActiveCount];
        _free[_freeCount++] = index;
    }

    private static void Release(VfxEffectInstance effect)
    {
        effect.Node.Visible = false;
        effect.Presented = false;
        effect.Owner = null;
        effect.Offset = Vector2.Zero;
        effect.Origin = Vector2.Zero;
        effect.ProjectileItem = 0;
        effect.ProjectileSequence = 0;
        effect.Endpoint = Vector2.Zero;
        effect.StartSeconds = 0;
        effect.AnimationStartSeconds = 0;
        effect.Duration = 0;
        effect.Local = false;
        effect.Frame = -1;
    }

    public void Clear()
    {
        for (var i = 0; i < ActiveCount; i++) Release(_effects[_active[i]]);
        ActiveCount = 0;
        _freeCount = _free.Length;
        for (var i = 0; i < _free.Length; i++) _free[i] = _free.Length - i - 1;
    }
}
