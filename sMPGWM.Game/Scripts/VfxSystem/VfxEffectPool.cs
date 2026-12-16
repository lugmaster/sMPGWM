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
    private readonly double[]? _frameEnds;
    private readonly ExplosionDefinition? _explosion;
    private int _freeCount;
    private int _highWater;
    private long _dropped;
    public int ActiveCount { get; private set; }
    public EffectPoolMetrics Metrics => new(_effects.Length, ActiveCount, _highWater, _dropped);
    internal event Action<Vector2>? Presented;

    public VfxEffectPool(Node parent, int capacity, VfxEffectKind kind, double duration,
        PackedScene? scene = null, double[]? frameEnds = null, Texture2D? texture = null,
        ExplosionDefinition? explosion = null, string namePrefix = "Effect", int zIndex = 10,
        ShaderMaterial? visualMaterial = null, StringName? animationName = null, ToolPresentationProfile? toolProfile = null)
    {
        ArgumentNullException.ThrowIfNull(parent);
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (!double.IsFinite(duration) || duration <= 0) throw new ArgumentOutOfRangeException(nameof(duration));
        if (kind == VfxEffectKind.Explosion && (texture == null || explosion == null))
            throw new ArgumentException("Explosion pools require prepared texture and animation settings.");
        if (kind == VfxEffectKind.ToolBeam)
        {
            ArgumentNullException.ThrowIfNull(toolProfile);
            scene = toolProfile.Beam;
        }
        if (kind is not (VfxEffectKind.Shield or VfxEffectKind.Explosion) && scene == null)
            throw new ArgumentException("Effect pools require a prepared scene.");
        _kind = kind;
        _duration = duration;
        _frameEnds = frameEnds;
        _explosion = explosion;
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
                _ => scene!.Instantiate<Node2D>()
            };
            node.Name = namePrefix + i;
            node.Visible = false;
            node.ProcessMode = Node.ProcessModeEnum.Disabled;
            node.ZIndex = zIndex;
            parent.AddChild(node);
            var visual = node.GetNodeOrNull<CanvasItem>("Visual");
            if (visualMaterial != null)
            {
                visual.UseParentMaterial = false;
                visual.Material = visualMaterial;
            }
            var animation = visual as AnimatedSprite2D;
            animation?.Stop();
            if (animationName != null) animation!.Animation = animationName;
            if (kind == VfxEffectKind.ToolBeam) ((ToolBeamEffect)node).Initialize(toolProfile!);
            _effects[i] = new(node, animation);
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
        effect.Duration = lifetime;
        effect.Local = local;
        effect.Owner = null;
        effect.Offset = Vector2.Zero;
        effect.Origin = position;
        effect.Endpoint = position;
        effect.Frame = -1;
        effect.Node.Transform = effect.InitialTransform;
        effect.Node.GlobalPosition = position;
        effect.Node.GlobalRotation = angle;
        effect.Node.Modulate = Colors.White;
        effect.Node.SelfModulate = Colors.White;
        if (effect.Animation != null)
        {
            effect.Animation.Stop();
            effect.Animation.SpeedScale = 1;
            effect.Animation.SetFrameAndProgress(0, 0);
        }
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
        if (!effect.Presented)
        {
            effect.Node.Visible = true;
            effect.Presented = true;
            Presented?.Invoke(effect.Origin);
        }
        var age = Math.Max(0, nowSeconds - effect.StartSeconds);
        if (_kind == VfxEffectKind.Muzzle && GodotObject.IsInstanceValid(effect.Owner))
        {
            effect.Node.GlobalPosition = effect.Owner!.GlobalTransform * effect.Offset;
            effect.Node.GlobalRotation = effect.Owner.GlobalRotation;
        }
        else if (_kind is VfxEffectKind.Tracer or VfxEffectKind.Projectile)
            effect.Node.GlobalPosition = effect.Origin.Lerp(effect.Endpoint, (float)Math.Clamp(age / effect.Duration, 0, 1));
        if (effect.Animation != null && _frameEnds != null)
        {
            if (_kind == VfxEffectKind.Projectile) age %= _frameEnds[^1];
            var frame = 0;
            while (frame < _frameEnds.Length - 1 && age + 1e-9 >= _frameEnds[frame]) frame++;
            var start = frame == 0 ? 0 : _frameEnds[frame - 1];
            effect.Animation.SetFrameAndProgress(frame, (float)Math.Clamp((age - start) / (_frameEnds[frame] - start), 0, 1));
        }
        if (_kind == VfxEffectKind.Shield)
            effect.Node.Modulate = new Color(1, 1, 1, (float)Math.Clamp(1 - age / effect.Duration, 0, 1));
        else if (_kind == VfxEffectKind.ToolBeam)
            effect.Beam!.SetPhase((float)Math.Clamp(age / effect.Duration, 0, 1));
        else if (_kind == VfxEffectKind.Explosion)
        {
            var frame = Math.Min((int)((age + 1e-9) * _explosion!.FramesPerSecond), _explosion.FrameCount - 1);
            if (effect.Frame != frame)
            {
                effect.Sprite!.Frame = frame;
                effect.Frame = frame;
            }
        }
    }

    internal void EndProjectile(ulong item, long sequence)
    {
        for (var i = 0; i < ActiveCount; i++)
        {
            var effect = _effects[_active[i]];
            if (effect.ProjectileItem != item || effect.ProjectileSequence != sequence) continue;
            ReleaseAt(i);
            return;
        }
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
        effect.Duration = 0;
        effect.Local = false;
        effect.Frame = -1;
        effect.Animation?.Stop();
    }

    public void Clear()
    {
        for (var i = 0; i < ActiveCount; i++) Release(_effects[_active[i]]);
        ActiveCount = 0;
        _freeCount = _free.Length;
        for (var i = 0; i < _free.Length; i++) _free[i] = _free.Length - i - 1;
    }
}
