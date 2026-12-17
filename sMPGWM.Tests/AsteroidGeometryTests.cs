using Godot;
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

    private static bool Contains(Vector2[][] pieces, Vector2 point)
    {
        foreach (var piece in pieces)
            if (Geometry2D.IsPointInPolygon(point, piece)) return true;
        return false;
    }
}
