using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class MiningTargetTests
{
    private readonly Transform2D _transform = new(0.73f, new Vector2(220, -60));
    private TestWorldContext _context = null!;
    private GameWorld World => _context.GameWorld;
    private Vector2[][] _polygons = null!;

    [SetUp]
    public async Task SetUp()
    {
        using var preparation = new SynchronousAsteroidPreparation();
        var assets = AsteroidRuntimeTestData.Assets();
        var family = assets.Definitions.Fields[0].Families[0].FamilyIndex;
        var appearance = assets.Definitions.Families[family].AppearanceIndices[0];
        _polygons = assets.Appearances[appearance].Polygons;
        var layout = new AsteroidFieldLayout(1, 2,
            [new AsteroidFieldRecord(1, 0, _transform.Origin, 1) { Radius = 1500 }],
            [new AsteroidInstanceRecord(1, 1, appearance, _transform.Origin, _transform.Rotation)]);
        _context = new TestWorldContext(authoritative: false);
        await World.InstallAsteroidFieldAsync(assets, layout, [new AsteroidMiningState(1, 100, 0).Snapshot],
            () => throw new AssertionException("One asteroid should fit in the test frame."), CancellationToken.None);
    }

    [TearDown]
    public void TearDown() => _context.Dispose();

    [TestCase(true)]
    [TestCase(false)]
    public void RotatedStrokesStayOnOneConvexPieceAndInsideMountRange(bool partial)
    {
        Assert.That(World.MarkAsteroidFieldSynchronized(1, 1), Is.True);
        var nearest = float.PositiveInfinity;
        foreach (var polygon in _polygons)
        {
            var previous = _transform * polygon[^1];
            foreach (var point in polygon)
            {
                var current = _transform * point;
                nearest = Math.Min(nearest, Geometry2D.GetClosestPointToSegment(Vector2.Zero, previous, current).Length());
                previous = current;
            }
        }
        Assert.That(World.IsMiningTargetInRange(1, 1, Vector2.Zero, nearest - 0.1f), Is.False);
        Assert.That(World.TryGetMiningStroke(1, 1, Vector2.Zero, nearest - 0.1f, 1, out _, out _), Is.False);
        var range = partial ? nearest + 2 : 500;
        Assert.That(World.IsMiningTargetInRange(1, 1, Vector2.Zero, range), Is.True);
        var angles = new HashSet<float>();
        var inverse = _transform.AffineInverse();
        for (ulong seed = 0; seed < 32; seed++)
        {
            Assert.That(World.TryGetMiningStroke(1, 1, Vector2.Zero, range, seed, out var start, out var end), Is.True);
            Assert.That(World.TryGetMiningStroke(1, 1, Vector2.Zero, range, seed, out var a, out var b), Is.True);
            Assert.That((a, b), Is.EqualTo((start, end)));
            Assert.That(start.Length(), Is.LessThanOrEqualTo(range));
            Assert.That(end.Length(), Is.LessThanOrEqualTo(range));
            Assert.That(start.DistanceTo(end), Is.InRange(0.0001f, 14.001f));
            var samePiece = false;
            foreach (var polygon in _polygons)
                if (Geometry2D.IsPointInPolygon(inverse * start, polygon) &&
                    Geometry2D.IsPointInPolygon(inverse * end, polygon)) samePiece = true;
            Assert.That(samePiece, Is.True);
            angles.Add(start.Angle());
        }
        Assert.That(angles.Count, Is.GreaterThan(20));
    }

    [Test]
    public void UnsynchronizedUnknownStaleAndDepletedAsteroidsAreUnreachable()
    {
        Reject(1, 1);
        Assert.That(World.MarkAsteroidFieldSynchronized(1, 1), Is.True);
        Reject(2, 1);
        Reject(1, 2);
        var state = new AsteroidMiningState(1, 100, 0);
        state.Mine(100, 1, 100, 1, _ => true);
        Assert.That(World.ApplyAsteroidMining(state.Snapshot), Is.True);
        Reject(1, 1);

        void Reject(long id, long generation)
        {
            Assert.That(World.IsMiningTargetInRange(id, generation, Vector2.Zero, 500), Is.False);
            Assert.That(World.TryGetMiningStroke(id, generation, Vector2.Zero, 500, 1, out _, out _), Is.False);
        }
    }
}
