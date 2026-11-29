using System;
using Godot;
using sMPGWM.Scripts.ParallaxSystem;

namespace sMPGWM.Scripts.UniverseSystem;

public partial class CelestialPresenter : Node
{
    private const int MapBakeBatchSize = 4;
    public SpaceLayerOrder LayerOrder { get; init; } = SpaceLayerOrder.Default;
    public bool MapOnly { get; init; }
    public int ResidentBodyCount { get; private set; }
    // Generated RGBA8 storage; shared source rigs are bounded by orb count, not body count.
    public long CachedTextureBytes => _cacheBytes + MapTextureBytes + BakeTextureBytes;
    public long MapTextureBytes { get; private set; }
    public long BakeTextureBytes { get; private set; }
    public int PreparedBodyCount => _cachedCount;
    public int PendingBakeCount => (_pending < 0 ? 0 : 1) + _mapPendingCount;
    public bool IsCoverageReady { get; private set; }
    public bool AreMapTexturesReady => _headless || LayerOrder.CelestialCanvasLayer == null ||
        _manifest != null && _mapCompleted == _manifest.Bodies.Length;
    public event Action<string>? Failed;
    public Texture2D?[] MapTextures { get; private set; } = Array.Empty<Texture2D?>();

    private UniverseManifest? _manifest;
    private ProjectedCelestialIndex? _index;
    private Parallax2D? _view;
    private Viewport? _viewport;
    private Sprite2D?[] _sprites = Array.Empty<Sprite2D?>();
    private ImageTexture?[] _textures = Array.Empty<ImageTexture?>();
    private Sprite2D[] _freeSprites = Array.Empty<Sprite2D>();
    private int _freeSpriteCount;
    private double[] _lastWanted = Array.Empty<double>();
    private bool[] _wanted = Array.Empty<bool>();
    private bool[] _resident = Array.Empty<bool>();
    private bool[] _visible = Array.Empty<bool>();
    private int[] _wantedIndices = Array.Empty<int>();
    private int[] _residentIndices = Array.Empty<int>();
    private int[] _cachedIndices = Array.Empty<int>();
    private int[] _cachePositions = Array.Empty<int>();
    private int _wantedCount, _residentCount, _cachedCount;
    private CelestialTextureBaker? _worldBaker;
    private CelestialTextureBaker[] _mapBakers = Array.Empty<CelestialTextureBaker>();
    private int _mapResolution, _mapNext, _mapCompleted, _mapPendingStart, _mapPendingCount;
    private long _mapReservation, _cacheBytes;
    private long _visibleTextureBytes;
    private Rect2 _coverageBounds;
    private bool _coverageDirty = true;
    private bool _headless, _failed, _frameDrawn;
    private int _pending = -1;
    private double _clock;

    public void Configure(UniverseManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (ReferenceEquals(_manifest, manifest)) return;
        ReleaseTextures();
        _manifest = manifest;
        _headless = DisplayServer.GetName() == "headless";
        MapTextures = new Texture2D?[manifest.Bodies.Length];
        _mapResolution = manifest.Bodies.Length * 64L * 64 * 4 <= UniverseStreamingConfig.MapTextureBudgetBytes ? 64 : 32;
        _mapNext = _mapCompleted = _mapPendingCount = 0;
        _mapReservation = _headless || LayerOrder.CelestialCanvasLayer == null ? 0 : manifest.Bodies.Length * _mapResolution * _mapResolution * 4L;
        if (!_headless && LayerOrder.CelestialCanvasLayer != null)
        {
            try
            {
                if (!MapOnly)
                {
                    _worldBaker = new CelestialTextureBaker(this, manifest.Orbs, 1);
                }
                _mapBakers = new CelestialTextureBaker[MapBakeBatchSize];
                for (var i = 0; i < _mapBakers.Length; i++)
                    _mapBakers[i] = new CelestialTextureBaker(this, manifest.Orbs, _mapResolution);
                BakeTextureBytes = _worldBaker?.TextureBytes ?? 0;
                foreach (var baker in _mapBakers) BakeTextureBytes += baker.TextureBytes;
            }
            catch { ReleaseTextures(); throw; }
        }
        _index = MapOnly || LayerOrder.CelestialCanvasLayer == null ? null
            : new ProjectedCelestialIndex(manifest.Bodies, LayerOrder.CelestialParallaxFactor);
        _sprites = new Sprite2D?[manifest.Bodies.Length];
        _textures = new ImageTexture?[manifest.Bodies.Length];
        _lastWanted = new double[manifest.Bodies.Length];
        _wanted = new bool[manifest.Bodies.Length];
        _resident = new bool[manifest.Bodies.Length];
        _visible = new bool[manifest.Bodies.Length];
        _wantedIndices = new int[manifest.Bodies.Length];
        _residentIndices = new int[manifest.Bodies.Length];
        _cachedIndices = new int[manifest.Bodies.Length];
        _cachePositions = new int[manifest.Bodies.Length];
        Array.Fill(_cachePositions, -1);
        _wantedCount = _residentCount = 0;
        _coverageDirty = true;
        _failed = false;
        IsCoverageReady = false;
        PrepareSprites();
        SetProcess(true);
    }

    public override void _Ready()
    {
        _viewport = GetViewport();
        _headless = DisplayServer.GetName() == "headless";
        ProcessPriority = 1001;
        RenderingServer.FramePostDraw += FrameDrawn;
        if (MapOnly || LayerOrder.CelestialCanvasLayer is not { } layer) return;
        var canvas = new CanvasLayer { Name = "CelestialBackground", Layer = layer,
            FollowViewportEnabled = true, FollowViewportScale = 1 };
        _view = new Parallax2D
        {
            Name = "Bodies", TextureFilter = CanvasItem.TextureFilterEnum.Linear,
            ScrollScale = Vector2.One * LayerOrder.CelestialParallaxFactor,
            FollowViewport = true, RepeatSize = Vector2.Zero,
            LimitBegin = Vector2.One * -1e30f, LimitEnd = Vector2.One * 1e30f
        };
        AddChild(canvas);
        canvas.AddChild(_view);
        PrepareSprites();
    }

    private void PrepareSprites()
    {
        if (_view == null || _headless || _manifest == null || _freeSprites.Length != 0) return;
        var smallestTextureBytes = long.MaxValue;
        foreach (var body in _manifest.Bodies)
        {
            var resolution = CelestialTextureFactory.Resolution(body, _manifest.Orbs[body.OrbIndex]);
            smallestTextureBytes = Math.Min(smallestTextureBytes, resolution * resolution * 4L);
        }
        var capacity = Math.Min(_manifest.Bodies.Length, (int)(UniverseStreamingConfig.MaximumVisibleTextureBytes / smallestTextureBytes));
        _freeSprites = new Sprite2D[capacity];
        for (var i = 0; i < capacity; i++)
        {
            var sprite = new Sprite2D { Visible = false, TextureRepeat = CanvasItem.TextureRepeatEnum.Disabled };
            _view.AddChild(sprite);
            _freeSprites[_freeSpriteCount++] = sprite;
        }
    }

    private void FrameDrawn() => _frameDrawn = true;

    public override void _Process(double delta)
    {
        if (_failed || _manifest == null || _viewport == null) return;
        try
        {
            CompleteBakes();
            PrepareMapBatch();
            UpdateCoverage(delta);
            if (MapOnly && AreMapTexturesReady) SetProcess(false);
        }
        catch (Exception error) { ReportFailure("Celestial preparation failed: " + error.Message); }
    }

    private void CompleteBakes()
    {
        if (!_frameDrawn) return;
        _frameDrawn = false;
        if (_pending >= 0)
        {
            var body = _manifest!.Bodies[_pending];
            var resolution = CelestialTextureFactory.Resolution(body, _manifest.Orbs[body.OrbIndex]);
            var texture = _worldBaker!.Complete();
            _textures[_pending] = texture;
            var sprite = _freeSprites[--_freeSpriteCount];
            sprite.Name = "Body" + body.Id;
            sprite.Texture = texture;
            sprite.Position = body.Position * LayerOrder.CelestialParallaxFactor;
            sprite.Scale = Vector2.One * (body.Radius * 2 / resolution);
            sprite.ZIndex = body.Id;
            _sprites[_pending] = sprite;
            _cachePositions[_pending] = _cachedCount;
            _cachedIndices[_cachedCount++] = _pending;
            _pending = -1;
        }
        for (var i = 0; i < _mapPendingCount; i++)
        {
            MapTextures[_mapPendingStart + i] = _mapBakers[i].Complete();
            MapTextureBytes += _mapResolution * _mapResolution * 4L;
            _mapCompleted++;
        }
        _mapPendingCount = 0;
        if (AreMapTexturesReady && _mapBakers.Length != 0)
        {
            foreach (var baker in _mapBakers) { BakeTextureBytes -= baker.TextureBytes; baker.Dispose(); }
            _mapBakers = Array.Empty<CelestialTextureBaker>();
        }
    }

    private void PrepareMapBatch()
    {
        if (AreMapTexturesReady || _mapPendingCount != 0 || _mapNext == _manifest!.Bodies.Length) return;
        _mapPendingStart = _mapNext;
        while (_mapPendingCount < _mapBakers.Length && _mapNext < _manifest.Bodies.Length)
            _mapBakers[_mapPendingCount++].Begin(_manifest.Bodies[_mapNext++]);
    }

    private void UpdateCoverage(double delta)
    {
        if (_index == null || _view == null) { IsCoverageReady = AreMapTexturesReady; return; }
        _clock += Math.Max(0, delta);
        var size = _viewport!.GetVisibleRect().Size;
        var transform = _viewport.CanvasTransform;
        if (!transform.IsFinite() || Mathf.IsZeroApprox(transform.Determinant())) return;
        var inverse = transform.AffineInverse();
        var center = inverse * (size / 2);
        var factor = LayerOrder.CelestialParallaxFactor;
        var projectedCenter = center * factor;
        var viewExtent = (inverse.X.Abs() * size.X + inverse.Y.Abs() * size.Y) / 2;
        var bounds = new Rect2(projectedCenter - viewExtent, viewExtent * 2);
        if (!bounds.IsFinite() || !bounds.End.IsFinite()) return;
        _view.ScrollOffset = size / 2 * (1 - factor);
        if (_coverageDirty || bounds != _coverageBounds)
        {
            _coverageBounds = bounds;
            for (var i = 0; i < _wantedCount; i++) _wanted[_wantedIndices[i]] = false;
            for (var i = 0; i < _residentCount; i++) _resident[_residentIndices[i]] = false;
            _wantedCount = _index.Query(bounds.Grow(SpaceLayerOrder.CelestialCacheMargin), _wantedIndices);
            for (var i = 0; i < _wantedCount; i++) _wanted[_wantedIndices[i]] = true;
            _residentCount = _index.Query(bounds.Grow(SpaceLayerOrder.CelestialResidentMargin), _residentIndices);
            for (var i = 0; i < _residentCount; i++) _resident[_residentIndices[i]] = true;
            ResidentBodyCount = _residentCount;
            _coverageDirty = false;
        }
        for (var slot = _cachedCount - 1; slot >= 0; slot--)
        {
            var id = _cachedIndices[slot];
            _visible[id] = false;
            _sprites[id]!.Visible = false;
            if (!_wanted[id] && _clock - _lastWanted[id] > UniverseStreamingConfig.RetentionSeconds) Release(id);
        }
        IsCoverageReady = AreMapTexturesReady;
        var next = -1;
        var bestPriority = int.MaxValue;
        var bestDistance = float.MaxValue;
        var viewportBounds = new Rect2(Vector2.Zero, size);
        _visibleTextureBytes = 0;
        for (var candidate = 0; candidate < _wantedCount; candidate++)
        {
            var i = _wantedIndices[candidate];
            _lastWanted[i] = _clock;
            var body = _manifest!.Bodies[i];
            var relative = body.Position * factor - projectedCenter;
            var screen = size / 2 + transform.BasisXform(relative);
            var extent = (transform.X.Abs() + transform.Y.Abs()) * body.Radius;
            var visible = _resident[i] && viewportBounds.Intersects(new Rect2(screen - extent, extent * 2), true);
            _visible[i] = visible;
            if (visible)
            {
                var visibleResolution = CelestialTextureFactory.Resolution(body, _manifest.Orbs[body.OrbIndex]);
                _visibleTextureBytes += visibleResolution * visibleResolution * 4L;
            }
            if (_sprites[i] is { } sprite) sprite.Visible = visible;
            if (_textures[i] != null) continue;
            if (visible) IsCoverageReady = false;
            if (i == _pending) continue;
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
        if (next < 0 || _pending >= 0) return;
        var selected = _manifest!.Bodies[next];
        var resolution = CelestialTextureFactory.Resolution(selected, _manifest.Orbs[selected.OrbIndex]);
        var bytes = resolution * resolution * 4L;
        if (!EvictFor(bytes, bestPriority))
        {
            if (bestPriority == 0) ReportFailure("Visible celestial textures exceed the streaming memory budget.");
            return;
        }
        BakeTextureBytes -= _worldBaker!.TextureBytes;
        _worldBaker.Resize(resolution);
        BakeTextureBytes += _worldBaker.TextureBytes;
        _worldBaker.Begin(selected);
        _cacheBytes += bytes;
        _pending = next;
    }

    private bool EvictFor(long bytes, int requestedPriority)
    {
        var worldBudget = Math.Max(UniverseStreamingConfig.WorldTextureBudgetBytes,
            Math.Min(_visibleTextureBytes, UniverseStreamingConfig.MaximumVisibleTextureBytes));
        // Reserve thumbnails, the resized bake target, the new texture and its CPU readback.
        while (_cacheBytes + bytes > worldBudget ||
               _cacheBytes + _mapReservation + BakeTextureBytes - _worldBaker!.TextureBytes + bytes * 3 > UniverseStreamingConfig.TextureBudgetBytes)
        {
            var oldest = -1;
            for (var slot = 0; slot < _cachedCount; slot++)
            {
                var i = _cachedIndices[slot];
                if (_visible[i]) continue;
                if (requestedPriority >= 1 && _resident[i] || requestedPriority >= 2 && _wanted[i]) continue;
                if (oldest < 0 || _lastWanted[i] < _lastWanted[oldest]) oldest = i;
            }
            if (oldest < 0) return false;
            Release(oldest);
        }
        return _freeSpriteCount > 0;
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
        var resolution = CelestialTextureFactory.Resolution(_manifest!.Bodies[index], _manifest.Orbs[_manifest.Bodies[index].OrbIndex]);
        var sprite = _sprites[index]!;
        sprite.Visible = false;
        sprite.Texture = null;
        sprite.Name = "CachedSprite" + index;
        _freeSprites[_freeSpriteCount++] = sprite;
        _sprites[index] = null;
        _textures[index]!.Dispose();
        _textures[index] = null;
        _cacheBytes -= resolution * resolution * 4L;
        var position = _cachePositions[index];
        var last = _cachedIndices[--_cachedCount];
        _cachedIndices[position] = last;
        _cachePositions[last] = position;
        _cachePositions[index] = -1;
    }

    private void ReleaseTextures()
    {
        while (_cachedCount > 0) Release(_cachedIndices[_cachedCount - 1]);
        for (var i = 0; i < _freeSpriteCount; i++) _freeSprites[i].Free();
        _freeSprites = Array.Empty<Sprite2D>();
        _freeSpriteCount = 0;
        foreach (var texture in MapTextures) texture?.Dispose();
        MapTextures = Array.Empty<Texture2D?>();
        _worldBaker?.Dispose();
        _worldBaker = null;
        foreach (var baker in _mapBakers) baker?.Dispose();
        _mapBakers = Array.Empty<CelestialTextureBaker>();
        _cacheBytes = MapTextureBytes = BakeTextureBytes = 0;
        _mapPendingCount = 0;
        _pending = -1;
        ResidentBodyCount = 0;
        IsCoverageReady = false;
    }

    public override void _ExitTree()
    {
        RenderingServer.FramePostDraw -= FrameDrawn;
        ReleaseTextures();
        _viewport = null;
        _view = null;
    }
}
