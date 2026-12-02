using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Tests;

[TestFixture, Category("Godot")]
public sealed class AsteroidGeometryTests
{
    [TestCase(0)]
    [TestCase(90)]
    [TestCase(180)]
    [TestCase(270)]
    public void ExtractionRestoresOwnedPixelsAndExcludesInterlockedNeighbor(int rotation)
    {
        using var atlas = Image.CreateEmpty(128, 128, false, Image.Format.Rgba8);
        atlas.Fill(Colors.Red);
        var cells = new[] { new Vector2I(0, 0), new Vector2I(1, 0), new Vector2I(0, 1) };
        foreach (var cell in cells)
        for (var y = cell.Y * 64; y < (cell.Y + 1) * 64; y++)
        for (var x = cell.X * 64; x < (cell.X + 1) * 64; x++)
        {
            var packed = rotation switch
            {
                90 => new Vector2I(127 - y, x), 180 => new Vector2I(127 - x, 127 - y),
                270 => new Vector2I(y, 127 - x), _ => new Vector2I(x, y)
            };
            atlas.SetPixelv(packed, new Color(x / 255f, y / 255f, 1));
        }
        using var extracted = AsteroidImageExtractor.Extract(atlas, new Rect2I(0, 0, 128, 128), cells, rotation);
        Assert.That(extracted.GetPixel(100, 100).A, Is.Zero);
        Assert.That(extracted.GetPixel(20, 90).B, Is.EqualTo(1));
        Assert.That(extracted.GetPixel(20, 90).R, Is.EqualTo(20 / 255f).Within(0.001));
        Assert.That(extracted.GetPixel(20, 90).G, Is.EqualTo(90 / 255f).Within(0.001));
    }

    [Test]
    public void ColliderPreservesExteriorCavityAndSignificantDisconnectedComponent()
    {
        using var image = Image.CreateEmpty(128, 128, false, Image.Format.Rgba8);
        image.Fill(Colors.Transparent);
        image.FillRect(new Rect2I(2, 2, 50, 110), Colors.White);
        image.FillRect(new Rect2I(2, 2, 110, 50), Colors.White);
        image.FillRect(new Rect2I(85, 85, 20, 20), Colors.White);
        var pieces = AsteroidColliderBuilder.Build(image, "test-L");
        Assert.That(AsteroidColliderBuilder.Validate(image, pieces, out var failure), Is.True, failure);
        Assert.That(Contains(pieces, new Vector2(70, 70) - new Vector2(64, 64)), Is.False);
        Assert.That(Contains(pieces, new Vector2(95, 95) - new Vector2(64, 64)), Is.True);
    }

    [Test]
    public void CachedGeometryMustRespectOutlineVertexLimit()
    {
        using var image = Image.CreateEmpty(64, 64, false, Image.Format.Rgba8);
        image.Fill(Colors.Transparent);
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
            if (new Vector2(x + 0.5f - 32, y + 0.5f - 32).LengthSquared() <= 28 * 28)
                image.SetPixel(x, y, Colors.White);
        var polygon = new Vector2[70];
        for (var i = 0; i < polygon.Length; i++) polygon[i] = Vector2.FromAngle(i * MathF.Tau / polygon.Length) * 28;
        Assert.That(AsteroidColliderBuilder.Validate(image, [polygon], out var failure), Is.False);
        Assert.That(failure, Does.Contain("Outline vertex count"));
    }

    [Test]
    public void CurrentAtlasPreparesEveryAppearance()
    {
        var document = GameplayTestData.Read("world/asteroids/asteroid_families.yml", "world/asteroids/asteroid_families.schema.yml");
        var images = new Dictionary<string, Image>();
        var total = 0;
        var failures = new List<string>();
        try
        {
            foreach (var definition in (JArray)document["images"]!)
            {
                var image = new Image();
                var bytes = Godot.FileAccess.GetFileAsBytes((string)definition["path"]!);
                Assert.That(image.LoadPngFromBuffer(bytes), Is.EqualTo(Error.Ok));
                images.Add((string)definition["id"]!, image);
            }
            foreach (var archetype in (JArray)document["archetypes"]!)
            foreach (var family in (JArray)archetype["families"]!)
            foreach (var appearance in (JArray)family["appearances"]!)
            {
                var rect = appearance["rect"]!;
                var cells = (JArray)appearance["footprint_cells"]!;
                var occupied = new Vector2I[cells.Count];
                for (var i = 0; i < cells.Count; i++) occupied[i] = new Vector2I((int)cells[i][0]!, (int)cells[i][1]!);
                var identity = $"{archetype["archetype_id"]}/{family["type_id"]}/{appearance["appearance_index"]}";
                using var isolated = AsteroidImageExtractor.Extract(images[(string)appearance["image"]!],
                    new Rect2I((int)rect[0]!, (int)rect[1]!, (int)rect[2]!, (int)rect[3]!), occupied,
                    (int)appearance["packing_rotation_degrees"]!);
                try { AsteroidColliderBuilder.Build(isolated, identity); }
                catch (InvalidOperationException error) { failures.Add(error.Message); }
                total++;
            }
        }
        finally { foreach (var image in images.Values) image.Dispose(); }
        Assert.That(total, Is.EqualTo(208));
        Assert.That(failures, Is.Empty, string.Join("\n", failures));
    }

    private static bool Contains(Vector2[][] pieces, Vector2 point)
    {
        foreach (var piece in pieces)
            if (Geometry2D.IsPointInPolygon(point, piece)) return true;
        return false;
    }
}
