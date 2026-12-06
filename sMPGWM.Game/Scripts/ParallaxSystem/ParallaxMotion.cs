using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace sMPGWM.Scripts.ParallaxSystem;

public partial class ParallaxMotion : Node2D
{
    private static readonly ContextLogger Log = new(nameof(ParallaxMotion));

    public ParallaxMotionConfig Config
    {
        get => _settings;
        set
        {
            if (_initialized) throw new InvalidOperationException("Background configuration is fixed for this instance.");
            _settings = value ?? throw new ArgumentNullException(nameof(value));
        }
    }

    public ulong? WorldSeed
    {
        get => _worldSeed;
        set
        {
            if (_initialized) throw new InvalidOperationException("A new world requires a new background instance.");
            _worldSeed = value;
        }
    }
    public bool IsCoverageReady { get; private set; }
    public int ResidentTileCount { get; private set; }
    public int PendingBakeCount { get; private set; }
    public long CachedTextureBytes { get; private set; }

    private ParallaxMotionConfig _config = null!;
    private ParallaxMotionConfig _settings = new();
    private ulong? _worldSeed;
    private Tile[] _tiles = Array.Empty<Tile>();
    private LayerView[] _views = Array.Empty<LayerView>();
    private CanvasLayer _baseCanvas = null!;
    private ColorRect _base = null!;
    private Shader _shader = null!;
    private ShaderMaterial _coarseMaterial = null!;
    private ShaderMaterial _detailMaterial = null!;
    private CancellationTokenSource _lifetime = null!;
    private Viewport _viewport = null!;
    private ulong _seed;
    private long _originX;
    private long _originY;
    private long _clock;
    private bool _initialized;
    private bool _coverageChanged = true;
    private bool _warnedCoverage;
    private Vector2 _presentedSize;

    public void SetWorldOrigin(long x, long y)
    {
        _originX = x;
        _originY = y;
        _coverageChanged = true;
    }

    public override void _Ready()
    {
        _config = Config;
        _config.Validate();
        _views = new LayerView[_config.LayerCount];
        ProcessPriority = _config.CameraUpdatePriority;
        _seed = WorldSeed ?? _config.DevelopmentSeed;
        _lifetime = new CancellationTokenSource();
        _viewport = GetViewport();
        _baseCanvas = new CanvasLayer { Name = "SpaceBackdrop", Layer = SpaceLayerOrder.BaseCanvasLayer };
        AddChild(_baseCanvas);
        _base = new ColorRect
        {
            Color = new Color((float)_config.BaseRed, (float)_config.BaseGreen, (float)_config.BaseBlue),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _baseCanvas.AddChild(_base);
        _shader = ResourceLoader.Load<Shader>("res://assets/world/parallax/baked_layer.gdshader", cacheMode: ResourceLoader.CacheMode.Ignore);
        _coarseMaterial = CreateMaterial(_config.CoarseResolution);
        _detailMaterial = CreateMaterial(_config.DetailResolution);
        for (var layer = 0; layer < _views.Length; layer++)
        {
            var definition = _config.GetLayer(layer);
            var canvas = new CanvasLayer { Name = definition.Name, Layer = _config.LayerOrder.BackgroundCanvasLayerFor(layer),
                Visible = _config.IsLayerEnabled(layer), FollowViewportEnabled = true, FollowViewportScale = 1 };
            AddChild(canvas);
            var node = new Parallax2D
            {
                Name = "Tiles",
                ScrollScale = Vector2.One * ((float)definition.ParallaxNumerator / _config.ParallaxDenominator),
                RepeatSize = Vector2.Zero,
                FollowViewport = true,
                LimitBegin = Vector2.One * -float.MaxValue / 4,
                LimitEnd = Vector2.One * float.MaxValue / 4
            };
            canvas.AddChild(node);
            _views[layer] = new LayerView(canvas, node, _config.TileWorldSizeForLayer(layer));
        }
        _tiles = new Tile[_config.MaxResidentTiles];
        for (var index = 0; index < _tiles.Length; index++) _tiles[index] = new Tile();
        _initialized = true;
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Background initialized: seed={_seed}, layers={_views.Length}, tileCapacity={_tiles.Length}.");
        UpdateCoverage();
        // Initial coarse coverage is prepared during scene loading, never during flight.
        foreach (var tile in _tiles)
        {
            if (tile.Wanted != ParallaxMotionConfig.VisiblePriority) continue;
            Install(tile, BakeTile(_config, _seed, tile.Layer, tile.X, tile.Y,
                _config.CoarseResolution, _lifetime.Token), _config.CoarseResolution);
        }
        PresentCoverage();
    }

    private ShaderMaterial CreateMaterial(int resolution)
    {
        var material = new ShaderMaterial { Shader = _shader };
        var padded = resolution + _config.GutterPixels * 2;
        material.SetShaderParameter("sample_region", new Vector2((float)_config.GutterPixels / padded, (float)resolution / padded));
        return material;
    }

    public override void _Process(double delta)
    {
        if (!_initialized) return;
        _clock++;
        UpdateCoverage();
        CompleteBakes();
        PresentCoverage();
        StartBakes();
#if DEBUG
        if (Log.IsEnabled(LogLevel.Trace)) Log.Trace($"Background frame={_clock}, residentTiles={ResidentTileCount}, pendingBakes={PendingBakeCount}, textureBytes={CachedTextureBytes}, coverageReady={IsCoverageReady}.");
#endif
    }

    private void UpdateCoverage()
    {
        var size = _viewport.GetVisibleRect().Size;
        _base.Size = size;
        if (_views.Length == 0) return;
        var canvas = _viewport.CanvasTransform;
        if (!canvas.IsFinite() || Mathf.IsZeroApprox(canvas.Determinant()))
        {
            RejectCoverage();
            return;
        }
        var inverse = canvas.AffineInverse();
        var center = inverse * (size / 2);
        var extent = (inverse.X.Abs() * size.X + inverse.Y.Abs() * size.Y) / 2;
        if (!extent.IsFinite() || extent.X / _config.TileWorldSize > _tiles.Length || extent.Y / _config.TileWorldSize > _tiles.Length)
        {
            RejectCoverage();
            return;
        }
        var required = 0L;
        for (var layer = 0; layer < _views.Length; layer++)
        {
            var view = _views[layer];
            if (!_config.IsLayerEnabled(layer)) continue;
            double offsetX;
            double offsetY;
            long originTileX;
            long originTileY;
            double originOffsetX;
            double originOffsetY;
            try
            {
                SplitLayerCoordinate(_config, _originX, center.X, layer, out view.CenterX, out offsetX);
                SplitLayerCoordinate(_config, _originY, center.Y, layer, out view.CenterY, out offsetY);
                SplitLayerCoordinate(_config, _originX, 0, layer, out originTileX, out originOffsetX);
                SplitLayerCoordinate(_config, _originY, 0, layer, out originTileY, out originOffsetY);
            }
            catch (ArgumentOutOfRangeException)
            {
                RejectCoverage();
                return;
            }
            // Rebase tile coordinates before conversion to float; native parallax supplies ordinary scrolling.
            var tileOrigin = new Vector2((float)((view.CenterX - originTileX) * view.TileSize - originOffsetX),
                (float)((view.CenterY - originTileY) * view.TileSize - originOffsetY));
            view.ScrollOffset = tileOrigin + size / 2 * (Vector2.One - view.Node.ScrollScale);
            view.CameraOffset = center - size / 2;
            var minX = view.CenterX + (long)Math.Floor((offsetX - extent.X) / view.TileSize);
            var maxX = view.CenterX + (long)Math.Floor((offsetX + extent.X) / view.TileSize);
            var minY = view.CenterY + (long)Math.Floor((offsetY - extent.Y) / view.TileSize);
            var maxY = view.CenterY + (long)Math.Floor((offsetY + extent.Y) / view.TileSize);
            if (minX < -_config.MaxCoordinateTile || maxX > _config.MaxCoordinateTile ||
                minY < -_config.MaxCoordinateTile || maxY > _config.MaxCoordinateTile)
            {
                RejectCoverage();
                return;
            }
            required += (maxX - minX + 1) * (maxY - minY + 1);
            if (view.MinX != minX || view.MaxX != maxX || view.MinY != minY || view.MaxY != maxY) _coverageChanged = true;
            view.MinX = minX; view.MaxX = maxX; view.MinY = minY; view.MaxY = maxY;
        }
        // Reserve room for both the displayed view and an entirely different destination.
        if (required > _tiles.Length / 2)
        {
            RejectCoverage();
            return;
        }
        _warnedCoverage = false;
        if (!_coverageChanged) return;
        _coverageChanged = false;
        foreach (var tile in _tiles) tile.Wanted = ParallaxMotionConfig.UnwantedPriority;
        // Pin cached destination tiles before assigning new slots.
        foreach (var tile in _tiles)
        {
            if (!tile.Assigned) continue;
            if (Contains(_views[tile.Layer], tile.X, tile.Y)) tile.Wanted = ParallaxMotionConfig.VisiblePriority;
        }
        for (var layer = 0; layer < _views.Length; layer++)
        {
            var view = _views[layer];
            for (var y = view.MinY; y <= view.MaxY; y++)
            for (var x = view.MinX; x <= view.MaxX; x++) Request(layer, x, y, ParallaxMotionConfig.VisiblePriority);
        }
        for (var layer = 0; layer < _views.Length; layer++)
        {
            if (!_config.IsLayerEnabled(layer)) continue;
            var view = _views[layer];
            for (var y = view.MinY - _config.PrefetchTiles; y <= view.MaxY + _config.PrefetchTiles; y++)
            for (var x = view.MinX - _config.PrefetchTiles; x <= view.MaxX + _config.PrefetchTiles; x++)
                if (!Contains(view, x, y)) Request(layer, x, y, ParallaxMotionConfig.PrefetchPriority);
        }
        foreach (var tile in _tiles)
            if (tile.Wanted == ParallaxMotionConfig.UnwantedPriority && tile.Job != null) tile.Cancellation?.Cancel();
    }

    private void RejectCoverage()
    {
        IsCoverageReady = false;
        _coverageChanged = true;
        if (!_warnedCoverage) Log.Warning("Parallax view exceeds configured coordinate/cache limits; retaining the last complete background.");
        _warnedCoverage = true;
    }

    private static bool Contains(LayerView view, long x, long y) =>
        x >= view.MinX && x <= view.MaxX && y >= view.MinY && y <= view.MaxY;

    private void Request(int layer, long x, long y, int priority)
    {
        if (x < -_config.MaxCoordinateTile || x > _config.MaxCoordinateTile ||
            y < -_config.MaxCoordinateTile || y > _config.MaxCoordinateTile) return;
        Tile? available = null;
        foreach (var tile in _tiles)
        {
            if (tile.Assigned && tile.Layer == layer && tile.X == x && tile.Y == y)
            {
                tile.Wanted = priority;
                tile.LastUse = _clock;
                return;
            }
            if (tile.Wanted != ParallaxMotionConfig.UnwantedPriority || tile.Displayed || tile.Job != null) continue;
            if (available == null || !tile.Assigned || tile.LastUse < available.LastUse) available = tile;
        }
        if (available == null)
        {
            if (priority == ParallaxMotionConfig.VisiblePriority) _coverageChanged = true;
            return;
        }
        ReleaseTexture(available);
        available.Assigned = true;
        available.Layer = layer; available.X = x; available.Y = y;
        available.Wanted = priority;
        available.LastUse = _clock;
        available.Failed = false;
    }

    private void CompleteBakes()
    {
        var uploads = 0;
        var bytes = 0L;
        foreach (var tile in _tiles)
        {
            var job = tile.Job;
            if (job == null || !job.IsCompleted) continue;
            if (job.IsCompletedSuccessfully && tile.Wanted != ParallaxMotionConfig.UnwantedPriority && !tile.Cancellation!.IsCancellationRequested)
            {
                if (uploads >= _config.MaxUploadsPerFrame || bytes + job.Result.Length > _config.MaxUploadBytesPerFrame) continue;
                Install(tile, job.Result, tile.JobResolution);
                uploads++;
                bytes += job.Result.Length;
            }
            else if (job.IsFaulted)
            {
                tile.Failed = true;
                Log.Error($"Background bake failed: layer={tile.Layer}, tile=({tile.X},{tile.Y}), resolution={tile.JobResolution}.", job.Exception!.GetBaseException());
            }
            tile.Job = null;
            tile.Cancellation!.Dispose();
            tile.Cancellation = null;
            PendingBakeCount--;
            if (tile.Wanted == ParallaxMotionConfig.UnwantedPriority) _coverageChanged = true;
        }
    }

    private void StartBakes()
    {
        for (var detail = 0; detail < 2; detail++)
        for (var priority = ParallaxMotionConfig.VisiblePriority; priority <= ParallaxMotionConfig.PrefetchPriority; priority++)
        foreach (var tile in _tiles)
        {
            if (PendingBakeCount >= _config.MaxConcurrentBakes) return;
            if (tile.Wanted != priority || tile.Job != null || tile.Failed) continue;
            var resolution = detail == 0 ? _config.CoarseResolution : _config.DetailResolution;
            if (detail == 0 ? tile.Texture != null : tile.Texture == null || tile.DetailTexture != null || resolution == _config.CoarseResolution) continue;
            tile.Cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            var token = tile.Cancellation.Token;
            tile.JobResolution = resolution;
            tile.Job = QueueBake(_config, _seed, tile.Layer, tile.X, tile.Y, resolution, token);
            PendingBakeCount++;
        }
    }

    private static Task<byte[]> QueueBake(ParallaxMotionConfig config, ulong seed, int layer,
        long x, long y, int resolution, CancellationToken token) =>
        Task.Run(() => BakeTile(config, seed, layer, x, y, resolution, token), token);

    private void Install(Tile tile, byte[] pixels, int resolution)
    {
        var width = resolution + _config.GutterPixels * 2;
        using var image = Image.CreateFromData(width, width, false, Image.Format.Rgba8, pixels);
        var texture = ImageTexture.CreateFromImage(image);
        if (resolution == _config.CoarseResolution)
        {
            tile.Texture = texture;
            ResidentTileCount++;
        }
        else tile.DetailTexture = texture;
        CachedTextureBytes += pixels.Length;
        if (tile.Sprite == null)
        {
            tile.Sprite = new Sprite2D
            {
                Centered = false, Visible = false,
                TextureFilter = TextureFilterEnum.Linear, TextureRepeat = TextureRepeatEnum.Disabled
            };
            _views[tile.Layer].Node.AddChild(tile.Sprite);
        }
        else if (tile.Sprite.GetParent() != _views[tile.Layer].Node) tile.Sprite.Reparent(_views[tile.Layer].Node, false);
    }

    private void PresentCoverage()
    {
        if (_warnedCoverage)
        {
            ScaleFrozenView();
            return;
        }
        var complete = true;
        for (var layer = 0; layer < _views.Length; layer++)
        {
            var view = _views[layer];
            var ready = 0L;
            view.DetailReady = true;
            foreach (var tile in _tiles)
            {
                if (tile.Wanted != ParallaxMotionConfig.VisiblePriority || tile.Layer != layer) continue;
                if (tile.Texture != null) ready++;
                if (tile.DetailTexture == null) view.DetailReady = false;
            }
            if (ready != (view.MaxX - view.MinX + 1) * (view.MaxY - view.MinY + 1)) complete = false;
        }
        IsCoverageReady = complete;
        // Retain the previous complete screen while a teleport's coarse coverage is prepared.
        if (!complete)
        {
            ScaleFrozenView();
            return;
        }
        _baseCanvas.Scale = Vector2.One;
        var firstPresentation = _presentedSize == Vector2.Zero;
        _presentedSize = _viewport.GetVisibleRect().Size;
        foreach (var view in _views)
        {
            view.Canvas.Scale = Vector2.One;
            if (!view.Canvas.FollowViewportEnabled)
            {
                view.Node.Transform = Transform2D.Identity;
                view.Canvas.FollowViewportEnabled = true;
                view.Node.IgnoreCameraScroll = false;
                view.Node.ScreenOffset = Vector2.Zero;
                view.Node.ScrollOffset = Vector2.Zero;
                view.Node.ScreenOffset = view.CameraOffset;
            }
            view.Node.ScrollOffset = view.ScrollOffset;
            if (firstPresentation || _viewport.GetCamera2D() == null) view.Node.ScreenOffset = view.CameraOffset;
            view.FrozenTransform = view.Node.GetGlobalTransformWithCanvas();
        }
        foreach (var tile in _tiles)
        {
            tile.Displayed = tile.Wanted == ParallaxMotionConfig.VisiblePriority;
            if (tile.Sprite == null) continue;
            tile.Sprite.Visible = tile.Displayed;
            if (!tile.Displayed) continue;
            var view = _views[tile.Layer];
            var resolution = view.DetailReady ? _config.DetailResolution : _config.CoarseResolution;
            if (tile.Resolution != resolution)
            {
                tile.Sprite.Texture = view.DetailReady ? tile.DetailTexture : tile.Texture;
                tile.Sprite.Material = view.DetailReady ? _detailMaterial : _coarseMaterial;
                tile.Sprite.Scale = Vector2.One * ((float)view.TileSize / _config.TextureSide(resolution));
                tile.Resolution = resolution;
            }
            tile.Sprite.Position = new Vector2((float)((tile.X - view.CenterX) * view.TileSize),
                (float)((tile.Y - view.CenterY) * view.TileSize));
        }
    }

    private void ScaleFrozenView()
    {
        foreach (var view in _views)
        {
            if (!view.Canvas.FollowViewportEnabled) continue;
            view.Node.IgnoreCameraScroll = true;
            view.Canvas.FollowViewportEnabled = false;
            view.Node.Transform = view.FrozenTransform;
        }
        if (_presentedSize.X > 0 && _presentedSize.Y > 0)
        {
            _baseCanvas.Scale = _viewport.GetVisibleRect().Size / _presentedSize;
            foreach (var view in _views) view.Canvas.Scale = _baseCanvas.Scale;
        }
    }

    private void ReleaseTexture(Tile tile)
    {
        if (tile.Texture == null) return;
        CachedTextureBytes -= _config.TextureBytes(_config.CoarseResolution);
        ResidentTileCount--;
        if (tile.Sprite != null) tile.Sprite.Texture = null;
        tile.Texture.Dispose();
        tile.Texture = null;
        if (tile.DetailTexture != null)
        {
            CachedTextureBytes -= _config.TextureBytes(_config.DetailResolution);
            tile.DetailTexture.Dispose();
            tile.DetailTexture = null;
        }
        tile.Resolution = 0;
    }

    internal static void SplitLayerCoordinate(ParallaxMotionConfig config, long origin, double local,
        int layer, out long tile, out double offset)
    {
        if (!double.IsFinite(local)) throw new ArgumentOutOfRangeException(nameof(local));
        var numerator = config.GetLayer(layer).ParallaxNumerator;
        var tileSize = config.TileWorldSizeForLayer(layer);
        var divisor = checked((long)tileSize * config.ParallaxDenominator);
        var quotient = Math.DivRem(origin, divisor, out var remainder);
        var localPosition = ((double)remainder + local) * numerator / config.ParallaxDenominator;
        var localTile = Math.Floor(localPosition / tileSize);
        if (Math.Abs(localTile) > config.MaxCoordinateTile) throw new ArgumentOutOfRangeException(nameof(local));
        if (quotient > config.MaxCoordinateTile || quotient < -config.MaxCoordinateTile)
            throw new ArgumentOutOfRangeException(nameof(origin));
        tile = checked(quotient * numerator + (long)localTile);
        if (tile < -config.MaxCoordinateTile || tile > config.MaxCoordinateTile) throw new ArgumentOutOfRangeException(nameof(origin));
        offset = localPosition - localTile * tileSize;
    }

    public override void _ExitTree()
    {
        if (!_initialized) return;
        _initialized = false;
        _lifetime.Cancel();
        foreach (var tile in _tiles)
        {
            // Workers hold only immutable data. Observe faults without touching nodes.
            if (tile.Job != null)
            {
                var cancellation = tile.Cancellation!;
                _ = tile.Job.ContinueWith(completed =>
                {
                    _ = completed.Exception;
                    cancellation.Dispose();
                }, TaskScheduler.Default);
                tile.Job = null;
                tile.Cancellation = null;
            }
            ReleaseTexture(tile);
        }
        _lifetime.Dispose();
        _coarseMaterial.Dispose();
        _detailMaterial.Dispose();
        _shader.Dispose();
        _tiles = Array.Empty<Tile>();
        PendingBakeCount = 0;
        IsCoverageReady = false;
    }

    private sealed class Tile
    {
        internal int Layer;
        internal long X;
        internal long Y;
        internal long LastUse;
        internal bool Assigned;
        internal bool Displayed;
        internal bool Failed;
        internal int Wanted;
        internal int Resolution;
        internal int JobResolution;
        internal ImageTexture? Texture;
        internal ImageTexture? DetailTexture;
        internal Sprite2D? Sprite;
        internal Task<byte[]>? Job;
        internal CancellationTokenSource? Cancellation;
    }

    private sealed class LayerView(CanvasLayer canvas, Parallax2D node, int tileSize)
    {
        internal readonly CanvasLayer Canvas = canvas;
        internal readonly Parallax2D Node = node;
        internal readonly int TileSize = tileSize;
        internal long MinX;
        internal long MaxX = -1;
        internal long MinY;
        internal long MaxY = -1;
        internal long CenterX;
        internal long CenterY;
        internal Transform2D FrozenTransform;
        internal Vector2 ScrollOffset;
        internal Vector2 CameraOffset;
        internal bool DetailReady;
    }
}
