using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameConfigSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class AsteroidBaselineCodecTests
{
    private static AsteroidBaseline Baseline(int count = 33)
    {
        var instances = new AsteroidInstanceRecord[count];
        for (var i = 0; i < instances.Length; i++) instances[i] = new(i + 1, 1, 0, new(i * 2, -i), i * 0.05f);
        return new(Guid.NewGuid(), 7, [new(1, 0, new(120, 360), count) { Radius = 1000 }], instances);
    }

    [Test]
    public void ConfiguredLimitControlsAdmissionAndPartialFinalChunk()
    {
        var original = GameConfig.AsteroidMaxInstancesPerField;
        var property = typeof(GameConfig).GetProperty(nameof(GameConfig.AsteroidMaxInstancesPerField))!;
        try
        {
            property.SetValue(null, 4101);
            var baseline = Baseline(4101);
            using var begin = AsteroidBaselineCodec.EncodeBegin(baseline);
            Assert.That(AsteroidBaselineCodec.TryReadBegin(begin, out _, out _, out var total, out var chunks, out _), Is.True);
            Assert.That(total, Is.EqualTo(4101));
            Assert.That(chunks, Is.EqualTo(129));
            using var last = AsteroidBaselineCodec.EncodeChunk(baseline, chunks - 1);
            Assert.That(AsteroidBaselineCodec.TryReadChunk(last, baseline.Fields[0].Center, out _, out _, out var index, out var rows), Is.True);
            Assert.That(index, Is.EqualTo(128));
            Assert.That(rows.Length, Is.EqualTo(5));
            Assert.That(rows[4], Is.EqualTo(baseline.Instances[4100]));
            property.SetValue(null, 4096);
            Assert.That(AsteroidBaselineCodec.TryReadBegin(begin, out _, out _, out _, out _, out _), Is.False);
            Assert.That(AsteroidBaselineCodec.TryReadChunk(last, baseline.Fields[0].Center, out _, out _, out _, out _), Is.False);
        }
        finally { property.SetValue(null, original); }
    }

    [Test]
    public void BeginAndChunksRoundTripUsingOnlyArraysAndScalars()
    {
        var baseline = Baseline();
        using var begin = AsteroidBaselineCodec.EncodeBegin(baseline);
        AssertScalars(begin);
        Assert.That(AsteroidBaselineCodec.TryReadBegin(begin, out var session, out var id, out var total,
            out var chunks, out var fields), Is.True);
        Assert.That(session, Is.EqualTo(baseline.Session));
        Assert.That(id, Is.EqualTo(7));
        Assert.That(total, Is.EqualTo(33));
        Assert.That(chunks, Is.EqualTo(2));
        Assert.That(fields, Is.EqualTo(baseline.Fields));
        for (var index = 0; index < chunks; index++)
        {
            using var chunk = AsteroidBaselineCodec.EncodeChunk(baseline, index);
            AssertScalars(chunk);
            Assert.That(AsteroidBaselineCodec.TryReadChunk(chunk, baseline.Fields[0].Center, out session, out id, out var chunkIndex, out var instances), Is.True);
            Assert.That(session, Is.EqualTo(baseline.Session));
            Assert.That(id, Is.EqualTo(7));
            Assert.That(chunkIndex, Is.EqualTo(index));
            Assert.That(instances.Length, Is.EqualTo(index == 0 ? 32 : 1));
            for (var i = 0; i < instances.Length; i++) Assert.That(instances[i], Is.EqualTo(baseline.Instances[index * 32 + i]));
        }
    }

    [Test]
    public void WirePositionsAreRelativeToTheFieldEnvelope()
    {
        var baseline = Baseline();
        using var chunk = AsteroidBaselineCodec.EncodeChunk(baseline, 0);
        using var rows = chunk[3].AsGodotArray();
        using var first = rows[0].AsGodotArray();
        Assert.That(first[3].AsSingle(), Is.EqualTo(-baseline.Fields[0].Center.X));
        Assert.That(first[4].AsSingle(), Is.EqualTo(-baseline.Fields[0].Center.Y));
    }

    [TestCase("Version")]
    [TestCase("session")]
    [TestCase("identity")]
    [TestCase("total")]
    [TestCase("chunks")]
    [TestCase("overflow")]
    [TestCase("dictionary")]
    [TestCase("nonfinite")]
    [TestCase("oversizeFieldList")]
    public void MalformedBeginIsRejected(string kind)
    {
        using var begin = AsteroidBaselineCodec.EncodeBegin(Baseline());
        using var fields = begin[5].AsGodotArray();
        using var field = fields[0].AsGodotArray();
        switch (kind)
        {
            case "Version": begin[0] = AsteroidBaselineProtocol.Version + 1; break;
            case "session": begin[1] = Guid.Empty.ToString("N"); break;
            case "identity": begin[2] = 0; break;
            case "total": begin[3] = 257; break;
            case "chunks": begin[4] = 1; break;
            case "overflow": field[0] = (long)int.MaxValue + 1; break;
            case "dictionary":
                using (var mapping = new Godot.Collections.Dictionary { ["Id"] = 1 }) fields[0] = mapping;
                break;
            case "nonfinite": field[2] = double.PositiveInfinity; break;
            case "oversizeFieldList": for (var i = 0; i < AsteroidBaselineProtocol.MaxFields; i++) fields.Add(field); break;
        }
        Assert.That(AsteroidBaselineCodec.TryReadBegin(begin, out _, out _, out _, out _, out _), Is.False);
    }

    [TestCase("index")]
    [TestCase("rowCount")]
    [TestCase("identity")]
    [TestCase("appearance")]
    [TestCase("nonfinite")]
    [TestCase("vector")]
    [TestCase("stringNumber")]
    public void MalformedChunkIsRejected(string kind)
    {
        using var chunk = AsteroidBaselineCodec.EncodeChunk(Baseline(), 0);
        using var rows = chunk[3].AsGodotArray();
        using var row = rows[0].AsGodotArray();
        switch (kind)
        {
            case "index": chunk[2] = AsteroidBaselineProtocol.MaxChunks; break;
            case "rowCount": rows.Add(row); break;
            case "identity": row[0] = long.MaxValue; break;
            case "appearance": row[2] = -1; break;
            case "nonfinite": row[5] = double.NaN; break;
            case "vector": row[3] = Vector2.Zero; break;
            case "stringNumber": row[4] = "42"; break;
        }
        Assert.That(AsteroidBaselineCodec.TryReadChunk(chunk, Vector2.Zero, out _, out _, out _, out _), Is.False);
    }

    private static void AssertScalars(Godot.Collections.Array values)
    {
        foreach (var value in values)
            if (value.VariantType == Variant.Type.Array)
            {
                using var nested = value.AsGodotArray();
                AssertScalars(nested);
            }
            else Assert.That(value.VariantType, Is.AnyOf(Variant.Type.Int, Variant.Type.Float, Variant.Type.String, Variant.Type.Bool));
    }
}
