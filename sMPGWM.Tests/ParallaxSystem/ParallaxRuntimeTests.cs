using System.Diagnostics;
using Godot;
using sMPGWM.Scripts.ParallaxSystem;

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
            var layer = second.GetNode<CanvasLayer>("SpaceBackground").GetChild<Node2D>(1);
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

    private static SubViewport CreateViewport()
    {
        var viewport = new SubViewport { Size = new Vector2I(1280, 720) };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(viewport);
        return viewport;
    }

    private static ParallaxMotion CreateBackground(SubViewport viewport)
    {
        var background = new ParallaxMotion
        {
            Config = new ParallaxMotionConfig
            {
                CoarseResolution = 16,
                DetailResolution = 16,
                PrefetchTiles = 0,
                MaxResidentTiles = 64
            }
        };
        viewport.AddChild(background);
        return background;
    }
}
