using System;
using Godot;
using sMPGWM.Scripts.ParallaxSystem;

namespace sMPGWM.Scripts.UniverseSystem;

public partial class CelestialPresenter : Node
{
    public SpaceLayerOrder LayerOrder { get; init; } = SpaceLayerOrder.Default;
    public int ResidentBodyCount { get; private set; }
    public long CachedTextureBytes { get; private set; }
    public int PreparedBodyCount { get; private set; }
    public int PendingBakeCount => _pending < 0 ? 0 : 1;
    public bool IsCoverageReady { get; private set; }
    public event Action<string>? Failed;

    public Texture2D?[] MapTextures { get; private set; } = Array.Empty<Texture2D?>();
    private SubViewport[] _mapViews = Array.Empty<SubViewport>();

    private UniverseManifest? _manifest;
    private ProjectedCelestialIndex? _index;
    private CanvasLayer? _canvas;
    private Parallax2D? _view;
    private Viewport? _viewport;
    private Sprite2D?[] _sprites = Array.Empty<Sprite2D?>();
    private SubViewport?[] _textures = Array.Empty<SubViewport?>();
    private double[] _lastWanted = Array.Empty<double>();
    private bool[] _wanted = Array.Empty<bool>();
    private bool[] _resident = Array.Empty<bool>();
    private bool[] _visible = Array.Empty<bool>();
    private int[] _candidates = Array.Empty<int>();
    private Rect2 _coverageBounds;
    private bool _coverageDirty = true;
    private bool _headless;
    private bool _failed;
    private int _pending = -1;
    private double _clock;

    public void Configure(UniverseManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (ReferenceEquals(_manifest, manifest)) return;
        ReleaseTextures();
        foreach (var view in _mapViews) view.Free();
        _manifest = manifest;
        MapTextures = new Texture2D?[manifest.Bodies.Length];
        _mapViews = new SubViewport[manifest.Bodies.Length];
        if (DisplayServer.GetName() != "headless")
        {
            for (var i = 0; i < manifest.Bodies.Length; i++)
            {
                var body = manifest.Bodies[i];
                var view = CelestialTextureFactory.Create(this, body, manifest.Orbs[body.OrbIndex]);
                view.Size = new Vector2I(64, 64);
                view.GetChild<Node2D>(0).Scale *= 64f / CelestialTextureFactory.Resolution(body);
                _mapViews[i] = view;
                MapTextures[i] = view.GetTexture();
            }
        }
        else _mapViews = Array.Empty<SubViewport>();
        if (LayerOrder.CelestialCanvasLayer == null)
        {
            IsCoverageReady = true;
            return;
        }
        _index = new ProjectedCelestialIndex(manifest.Bodies, LayerOrder.CelestialParallaxFactor);
        _sprites = new Sprite2D?[manifest.Bodies.Length];
        _textures = new SubViewport?[manifest.Bodies.Length];
        _lastWanted = new double[manifest.Bodies.Length];
        _wanted = new bool[manifest.Bodies.Length];
        _resident = new bool[manifest.Bodies.Length];
        _visible = new bool[manifest.Bodies.Length];
        _candidates = new int[manifest.Bodies.Length];
        _coverageDirty = true;
        _failed = false;
        IsCoverageReady = false;
    }

    public override void _Ready()
    {
        if (LayerOrder.CelestialCanvasLayer is not { } layer)
        {
            IsCoverageReady = true;
            SetProcess(false);
            return;
        }
        _viewport = GetViewport();
        _headless = DisplayServer.GetName() == "headless";
        ProcessPriority = 1001;
        _canvas = new CanvasLayer { Name = "CelestialBackground", Layer = layer,
            FollowViewportEnabled = true, FollowViewportScale = 1 };
        _view = new Parallax2D
        {
            Name = "Bodies", TextureFilter = CanvasItem.TextureFilterEnum.Linear,
            ScrollScale = Vector2.One * LayerOrder.CelestialParallaxFactor,
            FollowViewport = true, RepeatSize = Vector2.Zero,
            LimitBegin = Vector2.One * -1e30f, LimitEnd = Vector2.One * 1e30f
        };
        AddChild(_canvas);
        _canvas.AddChild(_view);
    }

    public override void _Process(double delta)
    {
        if (_failed || _manifest == null || _index == null || _viewport == null || _view == null) return;
        if (GetParent() is WorldSystem.GameWorld world) world.UpdateCelestialDiscovery();
        _clock += Math.Max(0, delta);
        var size = _viewport.GetVisibleRect().Size;
        var transform = _viewport.CanvasTransform;
        if (!transform.IsFinite() || Mathf.IsZeroApprox(transform.Determinant())) return;
        var inverse = transform.AffineInverse();
        var center = inverse * (size / 2);
        var factor = LayerOrder.CelestialParallaxFactor;
        var projectedCenter = center * factor;
        var viewExtent = (inverse.X.Abs() * size.X + inverse.Y.Abs() * size.Y) / 2;
        var bounds = new Rect2(projectedCenter - viewExtent, viewExtent * 2);
        if (!bounds.IsFinite() || !bounds.End.IsFinite()) return;
        // Camera2D supplies an offset from the viewport origin; the projection uses its center.
        _view.ScrollOffset = size / 2 * (1 - factor);
        if (_coverageDirty || bounds != _coverageBounds)
        {
            _coverageBounds = bounds;
            Array.Clear(_wanted);
            Array.Clear(_resident);
            var count = _index.Query(bounds.Grow(SpaceLayerOrder.CelestialCacheMargin), _candidates);
            for (var i = 0; i < count; i++) _wanted[_candidates[i]] = true;
            count = _index.Query(bounds.Grow(SpaceLayerOrder.CelestialResidentMargin), _candidates);
            for (var i = 0; i < count; i++) _resident[_candidates[i]] = true;
            ResidentBodyCount = count;
            _coverageDirty = false;
        }
        _pending = -1;
        IsCoverageReady = true;
        var next = -1;
        var bestPriority = int.MaxValue;
        var bestDistance = float.MaxValue;
        var viewportBounds = new Rect2(Vector2.Zero, size);
        for (var i = 0; i < _manifest.Bodies.Length; i++)
        {
            if (_wanted[i]) _lastWanted[i] = _clock;
            else if (_textures[i] != null && _clock - _lastWanted[i] > UniverseStreamingConfig.RetentionSeconds) Release(i);
            var body = _manifest.Bodies[i];
            var relative = body.Position * factor - projectedCenter;
            var screen = size / 2 + transform.BasisXform(relative);
            var extent = (transform.X.Abs() + transform.Y.Abs()) * body.Radius;
            var visible = _resident[i] && viewportBounds.Intersects(new Rect2(screen - extent, extent * 2), true);
            _visible[i] = visible;
            var sprite = _sprites[i];
            if (sprite != null)
            {
                sprite.Visible = visible;
            }
            if (!_wanted[i] || _textures[i] != null) continue;
            if (visible) IsCoverageReady = false;
            var priority = visible ? 0 : _resident[i] ? 1 : 2;
            var distance = relative.LengthSquared();
            if (priority < bestPriority || priority == bestPriority && distance < bestDistance)
            {
                next = i;
                bestPriority = priority;
                bestDistance = distance;
            }
        }
        if (_headless) { IsCoverageReady = true; return; }
        if (next < 0) return;
        var resolution = CelestialTextureFactory.Resolution(_manifest.Bodies[next]);
        var bytes = resolution * resolution * 4L;
        if (CachedTextureBytes + bytes > UniverseStreamingConfig.TextureBudgetBytes && !EvictFor(bytes, bestPriority))
        {
            if (bestPriority == 0) ReportFailure("Visible celestial textures exceed the streaming memory budget.");
            return;
        }
        var selected = _manifest.Bodies[next];
        SubViewport texture;
        try { texture = CelestialTextureFactory.Create(this, selected, _manifest.Orbs[selected.OrbIndex]); }
        catch (Exception error) { ReportFailure("Celestial texture construction failed: " + error.Message); return; }
        _textures[next] = texture;
        var created = new Sprite2D
        {
            Name = "Body" + selected.Id, Texture = texture.GetTexture(), Visible = false,
            Position = selected.Position * factor,
            Scale = Vector2.One * (selected.Radius * 2 / resolution),
            TextureRepeat = CanvasItem.TextureRepeatEnum.Disabled,
            ZIndex = selected.Id
        };
        _view.AddChild(created);
        _sprites[next] = created;
        CachedTextureBytes += bytes;
        PreparedBodyCount++;
        _pending = next;
    }

    private bool EvictFor(long bytes, int requestedPriority)
    {
        while (CachedTextureBytes + bytes > UniverseStreamingConfig.TextureBudgetBytes)
        {
            var oldest = -1;
            for (var i = 0; i < _textures.Length; i++)
            {
                if (_textures[i] == null || _visible[i]) continue;
                if (requestedPriority >= 1 && _resident[i] || requestedPriority >= 2 && _wanted[i]) continue;
                if (oldest < 0 || _lastWanted[i] < _lastWanted[oldest]) oldest = i;
            }
            if (oldest < 0) return false;
            Release(oldest);
        }
        return true;
    }

    private void ReportFailure(string message)
    {
        _failed = true;
        IsCoverageReady = false;
        GD.PushError(message);
        Failed?.Invoke(message);
    }

    private void Release(int index)
    {
        if (_textures[index] == null) return;
        var resolution = CelestialTextureFactory.Resolution(_manifest!.Bodies[index]);
        _sprites[index]?.Free();
        _sprites[index] = null;
        _textures[index]!.Free();
        _textures[index] = null;
        CachedTextureBytes -= resolution * resolution * 4L;
        PreparedBodyCount--;
    }

    private void ReleaseTextures()
    {
        for (var i = 0; i < _textures.Length; i++) Release(i);
        _pending = -1;
        ResidentBodyCount = 0;
        IsCoverageReady = false;
    }

    public override void _ExitTree()
    {
        ReleaseTextures();
        foreach (var view in _mapViews) view.Free();
        _mapViews = Array.Empty<SubViewport>();
        _viewport = null;
        _view = null;
    }
}
