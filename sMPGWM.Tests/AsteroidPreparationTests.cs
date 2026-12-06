using System.Threading;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
[NonParallelizable]
public sealed class AsteroidPreparationTests
{
    [Test]
    public void BytePreservingPngInputLoadsFromPackageWithoutEditorSource()
    {
        var id = Guid.NewGuid().ToString("N");
        var source = ProjectSettings.GlobalizePath("user://" + id + ".png");
        var package = ProjectSettings.GlobalizePath("user://" + id + ".pck");
        var resource = "res://packaged_asteroids/" + id + ".png";
        try
        {
            using var image = Image.CreateEmpty(8, 8, false, Image.Format.Rgba8);
            image.Fill(Colors.White);
            Assert.That(image.SavePng(source), Is.EqualTo(Error.Ok));
            using var packer = new PckPacker();
            Assert.That(packer.PckStart(package), Is.EqualTo(Error.Ok));
            Assert.That(packer.AddFile(resource + ".bytes", source), Is.EqualTo(Error.Ok));
            Assert.That(packer.Flush(), Is.EqualTo(Error.Ok));
            Assert.That(ProjectSettings.LoadResourcePack(package), Is.True);
            Assert.That(Godot.FileAccess.FileExists(resource), Is.False);
            var bytes = AsteroidSourceReader.ReadImage(resource);
            using var decoded = new Image();
            Assert.That(decoded.LoadPngFromBuffer(bytes), Is.EqualTo(Error.Ok));
            Assert.That(decoded.GetSize(), Is.EqualTo(new Vector2I(8, 8)));
        }
        finally { System.IO.File.Delete(source); }
    }

    [Test]
    public void ColdAndWarmPreparationAgree()
    {
        var progress = 0;
        var coldSteps = new List<string>();
        var warmSteps = new List<string>();
        var cache = ProjectSettings.GlobalizePath("user://cache/preparation-test-" + Guid.NewGuid().ToString("N"));
        using var cold = AsteroidPreparation.BuildAsync(() => Task.CompletedTask,
            (done, total) => { Assert.That(done, Is.InRange(0, total)); progress = done; }, CancellationToken.None, cache, (step, _) => coldSteps.Add(step)).GetAwaiter().GetResult();
        using var warm = AsteroidPreparation.BuildAsync(() => Task.CompletedTask, (_, _) => { }, CancellationToken.None, cache, (step, _) => warmSteps.Add(step)).GetAwaiter().GetResult();
        Assert.That(coldSteps, Does.Contain("Asteroid appearances: generating and validating colliders"));
        Assert.That(warmSteps, Does.Contain("Asteroid appearances: loading collider cache"));
        Assert.That(warmSteps, Does.Not.Contain("Asteroid appearances: generating and validating colliders"));
        Assert.That(warmSteps[^1], Is.EqualTo("Asteroid appearances: calculating catalogue compatibility checksum"));
        Assert.That(cold.Metrics.CacheHits, Is.Zero);
        Assert.That(progress, Is.EqualTo(208));
        Assert.That(warm.Metrics.CacheHits, Is.EqualTo(208));
        Assert.That(warm.Checksum, Is.EqualTo(cold.Checksum));
        TestContext.Out.WriteLine($"Asteroid preparation machine={System.Environment.MachineName} engine={Engine.GetVersionInfo()["string"]} cold={cold.Metrics} warm={warm.Metrics}");
    }

    [Test]
    public void CancellationDoesNotPublishPartialCatalogue()
    {
        using var cancellation = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => AsteroidPreparation.BuildAsync(
            () => { cancellation.Cancel(); return Task.CompletedTask; }, (_, _) => { }, cancellation.Token).GetAwaiter().GetResult());
    }
}
