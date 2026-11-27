using System.Diagnostics;
using Godot;
using sMPGWM.Scripts.ParallaxSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.ParallaxSystem;

[Category("Godot")]
public sealed class ParallaxRuntimeTests
{
    [Test]
    public void CachedFrameUpdatesDoNotAllocateManagedMemory()
    {
        var viewport = CreateViewport();
        try
        {
            var background = CreateBackground(viewport);
            Assert.That(background.IsCoverageReady, Is.True);
            for (var frame = 0; frame < 128; frame++) background._Process(1.0 / 60);
            Assert.That(background.PendingBakeCount, Is.Zero);

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var frame = 0; frame < 256; frame++) background._Process(1.0 / 60);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.Zero, "Cached camera/material updates must not allocate per frame.");
            Assert.That(background.IsCoverageReady, Is.True);
        }
        finally { viewport.Free(); }
    }

    [Test]
    public void UnsupportedCameraFootprintRetainsCacheAndRecoversWithoutBaking()
    {
        var viewport = CreateViewport();
        try
        {
            var background = CreateBackground(viewport);
            var resident = background.ResidentTileCount;
            var bytes = background.CachedTextureBytes;
            viewport.CanvasTransform = new Transform2D(new Vector2(0.001f, 0), new Vector2(0, 0.1f), Vector2.Zero);

            var watch = Stopwatch.StartNew();
            background._Process(1.0 / 60);
            watch.Stop();

            Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1)));
            Assert.That(background.IsCoverageReady, Is.False);
            Assert.That(background.ResidentTileCount, Is.EqualTo(resident));
            Assert.That(background.CachedTextureBytes, Is.EqualTo(bytes));
            Assert.That(background.PendingBakeCount, Is.Zero);

            viewport.CanvasTransform = Transform2D.Identity;
            background._Process(1.0 / 60);
            Assert.That(background.IsCoverageReady, Is.True);
            Assert.That(background.ResidentTileCount, Is.EqualTo(resident));
            Assert.That(background.PendingBakeCount, Is.Zero);
        }
        finally { viewport.Free(); }
    }

    [Test]
    public void LeavingTheTreeReleasesTexturesAndStopsProcessing()
    {
        var viewport = CreateViewport();
        ParallaxMotion? background = null;
        try
        {
            background = CreateBackground(viewport);
            Assert.That(background.ResidentTileCount, Is.GreaterThan(0));
            Assert.That(background.CachedTextureBytes, Is.GreaterThan(0));

            viewport.RemoveChild(background);
            background._Process(1.0 / 60);

            Assert.That(background.IsCoverageReady, Is.False);
            Assert.That(background.ResidentTileCount, Is.Zero);
            Assert.That(background.CachedTextureBytes, Is.Zero);
            Assert.That(background.PendingBakeCount, Is.Zero);
        }
        finally
        {
            if (background != null && background.GetParent() == null) background.Free();
            viewport.Free();
        }
    }

    [Test]
    public void DisposingOneInstanceDoesNotInvalidateAnotherInstancesMaterials()
    {
        var viewport = CreateViewport();
        try
        {
            var first = CreateBackground(viewport);
            var second = CreateBackground(viewport);
            var layer = second.GetNode<Node2D>("DeepSpace/Tiles");
            var sprite = layer.GetChild<Sprite2D>(0);
            var material = (ShaderMaterial)sprite.Material;
            var texture = sprite.Texture;
            var resident = second.ResidentTileCount;

            first.Free();
            second._Process(1.0 / 60);

            Assert.That(second.IsCoverageReady, Is.True);
            Assert.That(second.ResidentTileCount, Is.EqualTo(resident));
            Assert.That(GodotObject.IsInstanceValid(material), Is.True);
            Assert.That(GodotObject.IsInstanceValid(material.Shader), Is.True);
            Assert.That(GodotObject.IsInstanceValid(texture), Is.True);
            Assert.That(sprite.Texture, Is.SameAs(texture));
        }
        finally { viewport.Free(); }
    }

    [Test]
    public void BackgroundAndCelestialsUseTheSharedDrawingOrder()
    {
        var viewport = CreateViewport();
        try
        {
            var background = CreateBackground(viewport);
            var order = ParallaxTestLayers.Order;
            var celestials = new CelestialPresenter { LayerOrder = order };
            viewport.AddChild(celestials);
            Assert.That(celestials.GetNode<Parallax2D>("CelestialBackground/Bodies").ScrollScale,
                Is.EqualTo(Vector2.One * order.CelestialParallaxFactor));
            Assert.That(background.GetNode<CanvasLayer>("SpaceBackdrop").Layer, Is.EqualTo(SpaceLayerOrder.BaseCanvasLayer));
            var backgroundIndex = 0;
            foreach (var entry in order.BackToFront)
            {
                var canvas = entry.IsCelestial
                    ? celestials.GetNode<CanvasLayer>("CelestialBackground")
                    : background.GetNode<CanvasLayer>(entry.Name);
                var expected = entry.IsCelestial ? order.CelestialCanvasLayer!.Value : order.BackgroundCanvasLayerFor(backgroundIndex++);
                Assert.That(canvas.Layer, Is.EqualTo(expected), entry.Name);
            }
        }
        finally { viewport.Free(); }
    }

    [Test]
    public void FrozenCoverageResizesEveryBackgroundCanvasAndRecoveryResetsThem()
    {
        var viewport = CreateViewport();
        try
        {
            var background = CreateBackground(viewport);
            viewport.Size = new Vector2I(640, 360);
            viewport.CanvasTransform = new Transform2D(new Vector2(0.001f, 0), new Vector2(0, 0.1f), Vector2.Zero);
            background._Process(1.0 / 60);
            Assert.That(background.IsCoverageReady, Is.False);
            foreach (var child in background.GetChildren())
                if (child is CanvasLayer canvas)
                    Assert.That(canvas.Scale, Is.EqualTo(new Vector2(0.5f, 0.5f)), canvas.Name.ToString());

            viewport.Size = new Vector2I(1280, 720);
            viewport.CanvasTransform = Transform2D.Identity;
            background._Process(1.0 / 60);
            Assert.That(background.IsCoverageReady, Is.True);
            foreach (var child in background.GetChildren())
                if (child is CanvasLayer canvas)
                    Assert.That(canvas.Scale, Is.EqualTo(Vector2.One), canvas.Name.ToString());
        }
        finally { viewport.Free(); }
    }

    [Test]
    public void NativeScrollingPreservesLayerRatesAndFreezesTheLastCompleteScreen()
    {
        var viewport = CreateViewport();
        try
        {
            var camera = new Camera2D { Position = new Vector2(777, 333), IgnoreRotation = false, Rotation = 0.3f };
            viewport.AddChild(camera);
            camera.MakeCurrent();
            camera.ForceUpdateScroll();
            var background = CreateBackground(viewport);
            Assert.That(background.IsCoverageReady, Is.True);
            var snapshots = new Transform2D[ParallaxTestLayers.Order.BackgroundLayerCount];
            var views = new Parallax2D[snapshots.Length];
            for (var index = 0; index < views.Length; index++)
            {
                var entry = ParallaxTestLayers.Order.GetBackgroundLayer(index);
                views[index] = background.GetNode<Parallax2D>(entry.Name + "/Tiles");
                Assert.That(views[index].RepeatSize, Is.EqualTo(Vector2.Zero));
                Assert.That(views[index].ScrollScale, Is.EqualTo(Vector2.One * (entry.ParallaxNumerator / 100f)));
                snapshots[index] = views[index].GetGlobalTransformWithCanvas();
            }
            var delta = new Vector2(0.25f, -0.125f);
            camera.Position += delta;
            camera.ForceUpdateScroll();
            background._Process(1.0 / 60);
            Assert.That(background.IsCoverageReady, Is.True);
            for (var index = 0; index < views.Length; index++)
            {
                var transform = views[index].GetGlobalTransformWithCanvas();
                var expected = viewport.CanvasTransform.BasisXform(-delta * views[index].ScrollScale);
                Assert.That((transform.Origin - snapshots[index].Origin).DistanceTo(expected), Is.LessThan(0.002f));
                snapshots[index] = transform;
            }

            camera.Position = new Vector2(1_000_000, -1_000_000);
            camera.Zoom = new Vector2(0.001f, 0.001f);
            camera.ForceUpdateScroll();
            background._Process(1.0 / 60);
            Assert.That(background.IsCoverageReady, Is.False);
            for (var index = 0; index < views.Length; index++)
            {
                Assert.That(views[index].IgnoreCameraScroll, Is.True);
                Assert.That(views[index].GetGlobalTransformWithCanvas(), Is.EqualTo(snapshots[index]));
            }
            viewport.Size = new Vector2I(640, 360);
            camera.ForceUpdateScroll();
            background._Process(1.0 / 60);
            for (var index = 0; index < views.Length; index++)
                Assert.That(views[index].GetGlobalTransformWithCanvas().Origin.DistanceTo(snapshots[index].Origin / 2), Is.LessThan(0.002f));
            viewport.Size = new Vector2I(1280, 720);
            camera.Position = new Vector2(777, 333) + delta;
            camera.Zoom = Vector2.One;
            camera.ForceUpdateScroll();
            background._Process(1.0 / 60);
            Assert.That(background.IsCoverageReady, Is.True);
            for (var index = 0; index < views.Length; index++)
            {
                Assert.That(views[index].IgnoreCameraScroll, Is.False);
                Assert.That(views[index].GetGlobalTransformWithCanvas().Origin.DistanceTo(snapshots[index].Origin), Is.LessThan(0.002f));
            }
        }
        finally { viewport.Free(); }
    }

    [TestCase(1_000_000_000_000L)]
    [TestCase(-1_000_000_000_000L)]
    public void NativeScrollingRetainsSmallMovementAndEquivalentRebasesAtLargeOrigins(long origin)
    {
        var viewport = CreateViewport();
        try
        {
            var camera = new Camera2D { Position = new Vector2(1234, 5678) };
            viewport.AddChild(camera);
            camera.MakeCurrent();
            camera.ForceUpdateScroll();
            var background = new ParallaxMotion
            {
                Config = new ParallaxMotionConfig
                {
                    LayerOrder = new SpaceLayerOrder(ParallaxTestLayers.Stars("PrecisionStars", 3, 321)),
                    CoarseResolution = 16, DetailResolution = 16, PrefetchTiles = 0, MaxResidentTiles = 96
                }
            };
            background.SetWorldOrigin(origin, -origin);
            viewport.AddChild(background);
            var view = background.GetNode<Parallax2D>("PrecisionStars/Tiles");
            var before = view.GetGlobalTransformWithCanvas();
            camera.Position += new Vector2(0.125f, -0.125f);
            camera.ForceUpdateScroll();
            background._Process(1.0 / 60);
            Assert.That(background.IsCoverageReady, Is.True);
            var moved = view.GetGlobalTransformWithCanvas();
            Assert.That((moved.Origin - before.Origin).DistanceTo(new Vector2(-0.00375f, 0.00375f)), Is.LessThan(0.001f));
            var textures = background.ResidentTileCount;
            background.SetWorldOrigin(origin + 1000, -origin + 2000);
            camera.Position -= new Vector2(1000, 2000);
            camera.ForceUpdateScroll();
            background._Process(1.0 / 60);
            Assert.That(background.IsCoverageReady, Is.True);
            Assert.That(background.ResidentTileCount, Is.EqualTo(textures));
            Assert.That(view.GetGlobalTransformWithCanvas().Origin.DistanceTo(moved.Origin), Is.LessThan(0.001f));
        }
        finally { viewport.Free(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void NoBakedLayersAreReadyWithoutTexturesOrRecurringAllocations(bool includeCelestials)
    {
        var viewport = CreateViewport();
        try
        {
            var order = includeCelestials ? new SpaceLayerOrder(ParallaxTestLayers.Celestials) : new SpaceLayerOrder();
            var background = CreateBackground(viewport, order);
            for (var frame = 0; frame < 128; frame++) background._Process(1.0 / 60);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var frame = 0; frame < 256; frame++) background._Process(1.0 / 60);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(background.IsCoverageReady, Is.True);
            Assert.That(background.ResidentTileCount, Is.Zero);
            Assert.That(background.PendingBakeCount, Is.Zero);
            Assert.That(background.CachedTextureBytes, Is.Zero);
            Assert.That(allocated, Is.Zero);
            Assert.That(background.GetChildCount(), Is.EqualTo(1), "Only the solid backdrop remains.");
        }
        finally { viewport.Free(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void OmittedCelestialsStayReadyWhenConfiguredBeforeOrAfterEnteringTheTree(bool configureBeforeReady)
    {
        var viewport = CreateViewport();
        try
        {
            var presenter = new CelestialPresenter { LayerOrder = new SpaceLayerOrder() };
            var manifest = UniverseGenerator.GenerateDefault();
            if (configureBeforeReady) presenter.Configure(manifest);
            viewport.AddChild(presenter);
            if (!configureBeforeReady) presenter.Configure(manifest);
            presenter._Process(1.0 / 60);

            Assert.That(presenter.IsCoverageReady, Is.True);
            Assert.That(presenter.GetChildCount(), Is.Zero);
            Assert.That(presenter.PreparedBodyCount, Is.Zero);
            Assert.That(presenter.PendingBakeCount, Is.Zero);
            Assert.That(presenter.CachedTextureBytes, Is.Zero);
        }
        finally { viewport.Free(); }
    }

    [Test]
    public void SoloNewStarsRenderWithoutAnyDefaultBackgroundLayers()
    {
        var viewport = CreateViewport();
        try
        {
            var stars = ParallaxTestLayers.Stars("CustomDust", 37, 321);
            var order = new SpaceLayerOrder(stars);
            var background = CreateBackground(viewport, order);
            var canvas = background.GetNode<CanvasLayer>("CustomDust");

            Assert.That(background.IsCoverageReady, Is.True);
            Assert.That(background.ResidentTileCount, Is.GreaterThan(0));
            Assert.That(canvas.Layer, Is.EqualTo(order.BackgroundCanvasLayerFor(0)));
            Assert.That(canvas.GetNode<Node2D>("Tiles").GetChildCount(), Is.GreaterThan(0));
            Assert.That(background.HasNode("DeepSpace"), Is.False);
            Assert.That(background.HasNode("ForegroundStars"), Is.False);
        }
        finally { viewport.Free(); }
    }

    private static SubViewport CreateViewport()
    {
        var viewport = new SubViewport { Size = new Vector2I(1280, 720) };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(viewport);
        return viewport;
    }

    private static ParallaxMotion CreateBackground(SubViewport viewport, SpaceLayerOrder? order = null)
    {
        var background = new ParallaxMotion
        {
            Config = new ParallaxMotionConfig
            {
                LayerOrder = order ?? ParallaxTestLayers.Order,
                CoarseResolution = 16,
                DetailResolution = 16,
                PrefetchTiles = 0,
                MaxResidentTiles = 96
            }
        };
        viewport.AddChild(background);
        return background;
    }
}
