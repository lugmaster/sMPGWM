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
