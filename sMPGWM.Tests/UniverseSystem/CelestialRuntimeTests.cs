using Godot;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.UniverseSystem;

[Category("Godot")]
public sealed class CelestialRuntimeTests
{
    [Test]
    public void CachedCelestialFramesAllocateNoManagedMemory()
    {
        var viewport = CreateViewport();
        try
        {
            var manifest = UniverseGenerator.GenerateDefault();
            var camera = new Camera2D { Position = manifest.SpawnPosition };
            viewport.AddChild(camera);
            camera.MakeCurrent();
            var presenter = new CelestialPresenter();
            presenter.Configure(manifest);
            viewport.AddChild(presenter);
            camera.ForceUpdateScroll();
            for (var frame = 0; frame < 128; frame++)
            {
                var offset = frame % 32;
                camera.Position = manifest.SpawnPosition + new Vector2(offset * 20, offset);
                camera.ForceUpdateScroll();
                presenter._Process(1.0 / 60);
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var frame = 0; frame < 256; frame++)
            {
                var offset = frame % 32;
                camera.Position = manifest.SpawnPosition + new Vector2(offset * 20, offset);
                camera.ForceUpdateScroll();
                presenter._Process(1.0 / 60);
            }
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.Zero);
            Assert.That(presenter.ResidentBodyCount, Is.GreaterThan(0));
            Assert.That(presenter.IsCoverageReady, Is.True);
            Assert.That(presenter.CachedTextureBytes, Is.LessThanOrEqualTo(UniverseStreamingConfig.TextureBudgetBytes));
        }
        finally { viewport.Free(); }
    }

    [Test]
    public void RealCameraTravelAndViewChangesLeaveTheGeneratedUniverseUntouched()
    {
        var viewport = CreateViewport();
        try
        {
            var manifest = UniverseGenerator.GenerateDefault();
            var originalBodies = (UniverseBody[])manifest.Bodies.Clone();
            var originalSpawn = manifest.SpawnPosition;
            var originalBounds = manifest.Bounds;
            var originalIdentity = manifest.Identity;
            var camera = new Camera2D { IgnoreRotation = false };
            viewport.AddChild(camera);
            camera.MakeCurrent();
            var presenter = new CelestialPresenter();
            presenter.Configure(manifest);
            viewport.AddChild(presenter);
            var native = presenter.GetNode<Parallax2D>("CelestialBackground/Bodies");
            var canvas = presenter.GetNode<CanvasLayer>("CelestialBackground");
            Assert.That(native.RepeatSize, Is.EqualTo(Vector2.Zero));
            Assert.That(native.IgnoreCameraScroll, Is.False);
            Assert.That(native.FollowViewport, Is.True);
            Assert.That(canvas.FollowViewportEnabled, Is.True);
            Assert.That(canvas.FollowViewportScale, Is.EqualTo(1));

            for (var i = 0; i < manifest.Bodies.Length; i++)
            {
                camera.Position = originalBodies[i].Position;
                camera.Zoom = i % 2 == 0 ? Vector2.One : new Vector2(0.5f, 0.5f);
                camera.Rotation = i % 3 == 0 ? 0.7f : 0;
                viewport.Size = i % 2 == 0 ? new Vector2I(1280, 720) : new Vector2I(960, 640);
                camera.ForceUpdateScroll();
                presenter._Process(1.0 / 60);
                Assert.That(presenter.ResidentBodyCount, Is.GreaterThan(0), "Original body coordinate must have visual coverage.");
                Assert.That(native.ScrollOffset.DistanceTo((Vector2)viewport.Size * 0.5f * (Vector2.One - native.ScrollScale)), Is.LessThan(0.001f));
            }

            Assert.That(manifest.SpawnPosition, Is.EqualTo(originalSpawn));
            Assert.That(manifest.Bounds, Is.EqualTo(originalBounds));
            Assert.That(manifest.Identity, Is.EqualTo(originalIdentity));
            Assert.That(manifest.Bodies, Is.EqualTo(originalBodies));
            Assert.That(manifest.SpawnBodyId, Is.EqualTo(originalBodies[manifest.SpawnBodyId].Id));
        }
        finally { viewport.Free(); }
    }

    [Test]
    public void RotatedZoomedCameraUsesSessionParallaxAndKeepsPrefetchBounded()
    {
        var viewport = CreateViewport();
        try
        {
            var manifest = UniverseGenerator.GenerateDefault() with { ParallaxFactor = .23f };
            var camera = new Camera2D { Position = manifest.SpawnPosition, IgnoreRotation = false,
                Rotation = .73f, Zoom = Vector2.One * .4f };
            viewport.AddChild(camera);
            camera.MakeCurrent();
            var presenter = new CelestialPresenter();
            presenter.Configure(manifest);
            viewport.AddChild(presenter);
            camera.ForceUpdateScroll();
            presenter._Process(1.0 / 60);

            Assert.That(presenter.GetNode<Parallax2D>("CelestialBackground/Bodies").ScrollScale,
                Is.EqualTo(Vector2.One * manifest.ParallaxFactor));
            Assert.That(presenter.ResidentBodyCount, Is.GreaterThan(0));
            Assert.That(presenter.CachedTextureBytes, Is.LessThanOrEqualTo(UniverseStreamingConfig.TextureBudgetBytes));
            Assert.That(presenter.IsCoverageReady, Is.True);
        }
        finally { viewport.Free(); }
    }

    private static SubViewport CreateViewport()
    {
        var viewport = new SubViewport { Size = new Vector2I(1280, 720) };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(viewport);
        return viewport;
    }
}
