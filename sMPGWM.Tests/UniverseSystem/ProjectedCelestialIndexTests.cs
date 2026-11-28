using Godot;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.UniverseSystem;

public sealed class ProjectedCelestialIndexTests
{
    [TestCase(0f)]
    [TestCase(-0.03f)]
    [TestCase(float.NaN)]
    [TestCase(float.PositiveInfinity)]
    public void FactorMustBePositiveAndFinite(float factor)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new ProjectedCelestialIndex([], factor));

    [Test]
    public void EveryGeneratedBodyIsFoundAtItsOriginalCameraCoordinate()
    {
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "sMPGWM.Game/assets/game_data/orb_preset.yml")))
            directory = directory.Parent;
        Assert.That(directory, Is.Not.Null);
        var preset = UniversePreset.Parse(File.ReadAllText(Path.Combine(directory!.FullName, "sMPGWM.Game/assets/game_data/orb_preset.yml")));
        var manifest = UniverseGenerator.Generate(preset);
        var index = new ProjectedCelestialIndex(manifest.Bodies, 0.03f);
        var result = new int[manifest.Bodies.Length];
        foreach (var body in manifest.Bodies)
        {
            var projectedCamera = body.Position * 0.03f;
            var count = index.Query(new Rect2(projectedCamera - Vector2.One, Vector2.One * 2), result);
            Assert.That(result.AsSpan(0, count).Contains(body.Id), Is.True, $"Body {body.Id} at its original coordinate");
        }
    }

    [Test]
    public void DistantRealChunksUseProjectedRadiiWithoutChangingCanonicalBodies()
    {
        var body = Body(0, new Vector2(100_000, 0), 1000);
        var index = new ProjectedCelestialIndex([body], 0.03f);
        Span<int> result = stackalloc int[1];
        Assert.That(index.Query(new Rect2(2000, -1, 1, 2), result), Is.EqualTo(1), "The full 1000-unit radius surrounds the projected center at x=3000.");
        Assert.That(index.Query(new Rect2(1998, -1, 1, 2), result), Is.Zero);
        Assert.That(body.Position, Is.EqualTo(new Vector2(100_000, 0)));
        Assert.That(body.Radius, Is.EqualTo(1000));
    }

    [Test]
    public void OverlappingCellsReturnEachBodyOnceAndFilterExactBounds()
    {
        var index = new ProjectedCelestialIndex([Body(0, Vector2.Zero, 6000), Body(1, new Vector2(50_000, 0), 100)], 1);
        Span<int> result = stackalloc int[2];
        Assert.That(index.Query(new Rect2(-4096, -4096, 8192, 8192), result), Is.EqualTo(1));
        Assert.That(result[0], Is.Zero);
        Assert.That(index.Query(new Rect2(6001, 0, 1, 1), result), Is.Zero);
    }

    [TestCase(0.01f)]
    [TestCase(0.4f)]
    [TestCase(1f)]
    public void ProjectionPreservesFullRadiiAndAllowsOverlap(float factor)
    {
        var planet = Body(0, new Vector2(100_000, 0), 1024);
        var moon = Body(1, new Vector2(103_260, 0), 279);
        var index = new ProjectedCelestialIndex([planet, moon], factor);
        Span<int> result = stackalloc int[2];
        foreach (var body in new[] { planet, moon })
        {
            var center = body.Position * factor;
            var count = index.Query(new Rect2(center + new Vector2(body.Radius - 2, 0), Vector2.One), result);
            Assert.That(result[..count].Contains(body.Id), Is.True, "Full radius must remain visible at every factor.");
            count = index.Query(new Rect2(center + new Vector2(body.Radius + 2, 0), Vector2.One), result);
            Assert.That(result[..count].Contains(body.Id), Is.False);
        }
        if (factor == 0.01f)
            Assert.That(index.Query(new Rect2(planet.Position * factor, Vector2.One), result), Is.EqualTo(2),
                "Overlapping projected bodies are allowed and both must be returned.");
    }

    [Test]
    public void HugeViewsAndBodiesUseBoundedQueriesWithoutDuplicateResults()
    {
        var bodies = new[] { Body(0, Vector2.Zero, 1_000_000), Body(1, new Vector2(1e15f, -1e15f), 1e9f) };
        var index = new ProjectedCelestialIndex(bodies, 1);
        Span<int> result = stackalloc int[2];
        Assert.That(index.Query(new Rect2(-2e15f, -2e15f, 4e15f, 4e15f), result), Is.EqualTo(2));
        Assert.That(result[0], Is.Not.EqualTo(result[1]));
        Assert.That(index.Query(new Rect2(-1, -1, 2, 2), result), Is.EqualTo(1));
    }

    [Test]
    public void QueriesAllocateNoManagedMemoryAndSnapshotInputBounds()
    {
        var bodies = new[] { Body(0, Vector2.Zero, 6000), Body(1, new Vector2(50_000, 0), 100) };
        var index = new ProjectedCelestialIndex(bodies, 1);
        bodies[0] = Body(0, new Vector2(100_000, 0), 1);
        Span<int> result = stackalloc int[2];
        var bounds = new Rect2(-100, -100, 200, 200);
        for (var i = 0; i < 100; i++) index.Query(bounds, result);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var found = 0;
        for (var i = 0; i < 1000; i++) found += index.Query(bounds, result);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(found, Is.EqualTo(1000));
        Assert.That(allocated, Is.Zero);
    }

    private static UniverseBody Body(int id, Vector2 position, float radius)
        => new(id, -1, 0, UniverseBodyRole.Planet, position, radius, radius, 0, 1, 0, 0, Vector2.Zero, false);
}
