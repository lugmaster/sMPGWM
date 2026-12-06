using System.Buffers.Binary;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Tests;

public sealed class AsteroidCacheTests
{
    [Test]
    public void CacheRoundTripAndCorruptionRecovery()
    {
        var directory = Path.Combine(Path.GetTempPath(), "asteroid-cache-" + Guid.NewGuid().ToString("N"));
        try
        {
            var cache = new AsteroidColliderCache(directory);
            Vector2[][] pieces = [[new(0, 0), new(10, 0), new(0, 10)]];
            var key = new string('a', 64);
            Assert.That(cache.Read(key), Is.Null);
            cache.Write(key, pieces);
            Assert.That(cache.Read(key), Is.EqualTo(pieces));
            File.WriteAllBytes(Path.Combine(directory, key, "geometry.bin"), [0, 1, 2]);
            Assert.That(cache.Read(key), Is.Null);
            cache.Write(key, pieces);
            Assert.That(cache.Read(key), Is.EqualTo(pieces));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Test]
    public void InvalidGeometryIsRejectedAndCanBeReplaced()
    {
        var directory = Path.Combine(Path.GetTempPath(), "asteroid-cache-" + Guid.NewGuid().ToString("N"));
        try
        {
            var cache = new AsteroidColliderCache(directory);
            var key = new string('b', 64);
            Vector2[][] invalid =
            [
                [new(0, 0), new(10, 0), new(5, 2), new(10, 10), new(0, 10)],
                [new(0, 0), new(5, 0), new(10, 0)],
                [new(0, 0), new(10, 0), new(10, 0)],
                [new(0, 0), new(10, 10), new(0, 10), new(10, 0)],
                [new(0, 0), new(float.NaN, 0), new(0, 10)]
            ];
            foreach (var polygon in invalid)
            {
                cache.Write(key, [polygon]);
                Assert.That(cache.Read(key), Is.Null);
            }
            Vector2[][] valid = [[new(0, 0), new(10, 0), new(0, 10)]];
            cache.Write(key, valid);
            Assert.That(cache.Read(key), Is.EqualTo(valid));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Test]
    public void CacheKeyTracksGeometryInputs()
    {
        var entry = Appearance();
        var key = AsteroidColliderCache.ComputeKey(entry, "image", "engine", "profile");
        Assert.That(AsteroidColliderCache.ComputeKey(Appearance(), "image", "engine", "profile"), Is.EqualTo(key));
        Assert.That(AsteroidColliderCache.ComputeKey(entry, "edited-image", "engine", "profile"), Is.Not.EqualTo(key));
        Assert.That(AsteroidColliderCache.ComputeKey(entry, "image", "new-engine", "profile"), Is.Not.EqualTo(key));
        Assert.That(AsteroidColliderCache.ComputeKey(entry, "image", "engine", "new-profile"), Is.Not.EqualTo(key));
        Assert.That(AsteroidColliderCache.ComputeKey(Appearance(64), "image", "engine", "profile"), Is.Not.EqualTo(key));
        Assert.That(AsteroidColliderCache.ComputeKey(Appearance(rotation: 90), "image", "engine", "profile"), Is.Not.EqualTo(key));
        Assert.That(AsteroidColliderCache.ComputeKey(Appearance(cell: 1), "image", "engine", "profile"), Is.Not.EqualTo(key));
    }

    private static AsteroidAppearanceDefinition Appearance(int x = 0, int rotation = 0, int cell = 0) =>
        new(0, "atlas", "archetype", "type", 0, "image.png", new Rect2I(x, 0, 128, 128),
            [new Vector2I(cell, 0)], rotation);

    [TestCase(8192, 8192, false)]
    [TestCase(4096, 4096, true)]
    [TestCase(8193, 1, false)]
    [TestCase(0, 1, false)]
    public void PngDimensionsAreAdmittedBeforeDecode(int width, int height, bool valid)
    {
        byte[] header = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82, 0, 0, 0, 0, 0, 0, 0, 0];
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(16, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(20, 4), (uint)height);
        if (valid) Assert.That(AsteroidSourceReader.ReadPngSize(header, "fixture"), Is.EqualTo(new Vector2I((int)width, (int)height)));
        else Assert.Throws<ArgumentException>(() => AsteroidSourceReader.ReadPngSize(header, "fixture"));
    }
}
