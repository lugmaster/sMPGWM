using Godot;
using sMPGWM.Scripts.ToolSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Tests.VfxSystem;

internal sealed class VfxBenchmarkEmitter
{
    private readonly Node _parent;
    private readonly bool _pooled;
    private readonly VfxEffectKind _kind;
    private readonly PackedScene? _scene;
    private readonly Texture2D? _texture;
    private readonly ExplosionDefinition? _explosion;
    private readonly double _duration;
    private readonly VfxEffectPool _pool;
    private readonly VfxEffectInstance?[] _active = new VfxEffectInstance[512];
    private int _count;
    public long Spawned { get; private set; }
    public long Dropped => _pool.Metrics.Dropped;
    public int Active => _pooled ? _pool.ActiveCount : _count;

    public VfxBenchmarkEmitter(Node parent, bool pooled, VfxEffectKind kind, double duration,
        PackedScene? scene = null, double[]? frameEnds = null, Texture2D? texture = null, ExplosionDefinition? explosion = null, bool groupRenderer = false)
    {
        _parent = groupRenderer ? new Node2D() : parent;
        if (groupRenderer) parent.AddChild(_parent);
        _pooled = pooled; _kind = kind; _scene = scene; _texture = texture; _explosion = explosion; _duration = duration;
        // The unpooled control uses the production renderer with identical prepared assets and frame timing.
        var tool = kind == VfxEffectKind.ToolBeam ? VfxAssetProvider.Current.GetToolProfile(0) : null;
        _pool = new(_parent, pooled ? 64 : 1, kind, duration, scene, frameEnds, texture, explosion, toolProfile: tool);
    }

    public void Spawn(double now, Vector2 position)
    {
        VfxEffectInstance? effect;
        if (_pooled) effect = _pool.Acquire(now, now, true, position, 0);
        else
        {
            Node2D node = _kind switch
            {
                VfxEffectKind.Shield => new ShieldFlash(),
                VfxEffectKind.ToolBeam => VfxAssetProvider.Current.GetToolProfile(0).Beam.Instantiate<ToolBeamEffect>(),
                VfxEffectKind.Explosion => new Sprite2D
                {
                    Texture = _texture, Hframes = _explosion!.Columns, Vframes = _explosion.Rows,
                    Scale = Vector2.One * _explosion.Scale, TextureFilter = CanvasItem.TextureFilterEnum.Nearest
                },
                _ => _scene!.Instantiate<Node2D>()
            };
            node.ProcessMode = Node.ProcessModeEnum.Disabled;
            node.ZIndex = 10;
            _parent.AddChild(node);
            var animation = node.GetNodeOrNull<AnimatedSprite2D>("Visual");
            animation?.Stop();
            if (node is ToolBeamEffect beam) beam.Initialize(VfxAssetProvider.Current.GetToolProfile(0));
            effect = new(node, animation)
            {
                StartSeconds = now, Duration = _duration, Local = true, Origin = position, Endpoint = position
            };
            effect.Node.GlobalPosition = position;
            _active[_count++] = effect;
            _pool.Refresh(effect, now);
        }
        if (effect == null) return;
        Spawned++;
        effect.Endpoint = position + new Vector2(70, 0);
        if (effect.Node is ToolBeamEffect tool)
            tool.SetPulse(new(default, 0, 1, 1, 1, ToolKind.Mining, 0, 12, position, effect.Endpoint));
        _pool.Refresh(effect, now);
    }

    public void Advance(double now)
    {
        if (_pooled) { _pool.Advance(now, now); return; }
        for (var i = 0; i < _count;)
        {
            var effect = _active[i]!;
            if (now - effect.StartSeconds + 1e-9 >= _duration)
            {
                effect.Node.QueueFree();
                _active[i] = _active[--_count];
                _active[_count] = null;
            }
            else { _pool.Refresh(effect, now); i++; }
        }
    }
}
