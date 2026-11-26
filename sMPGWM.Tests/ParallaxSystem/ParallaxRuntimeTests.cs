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
