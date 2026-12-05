using Godot;
using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class AsteroidMiningCodecTests
{
    [Test]
    public void FractionalHarvestAndDepletedGenerationRoundTrip()
    {
        var state = new AsteroidMiningSnapshot(19, 100, 90, 100, 1, 1000.25m, true, 3, 7, -1);
        using var row = Encode(state);
        Assert.That(AsteroidMiningCodec.TryDecode(row, 0, out var decoded), Is.True);
        Assert.That(decoded, Is.EqualTo(state));
        state = state with { CurrentHardness = 0, ProcessedThreshold = 10, Active = false, DepletionTick = 500 };
        using var depleted = Encode(state);
        Assert.That(AsteroidMiningCodec.TryDecode(depleted, 0, out decoded), Is.True);
        Assert.That(decoded, Is.EqualTo(state));
    }

    [TestCase(0, 0)]
    [TestCase(3, -1)]
    [TestCase(4, 11)]
    [TestCase(AsteroidMiningCodec.Generation, 0)]
    [TestCase(AsteroidMiningCodec.Revision, 0)]
    public void InvalidIdentityAndMiningInvariantsAreRejected(int index, int invalid)
    {
        using var row = Encode(new(19, 100, 100, 0, 0, 0, true, 1, 1, -1));
        row[index] = invalid;
        Assert.That(AsteroidMiningCodec.TryDecode(row, 0, out _), Is.False);
    }

    [Test]
    public void NonfiniteHardnessAndInvalidFractionAreRejected()
    {
        using var row = Encode(new(19, 100, 100, 0, 0, 0, true, 1, 1, -1));
        row[2] = double.NaN;
        Assert.That(AsteroidMiningCodec.TryDecode(row, 0, out _), Is.False);
        row[2] = 100;
        row[AsteroidMiningCodec.RemainderLow] = 5500;
        Assert.That(AsteroidMiningCodec.TryDecode(row, 0, out _), Is.False);
    }
    [Test]
    public void FlatRowsPreserveExactDecimalBitsAndRejectInvalidOffsetsAndFlags()
    {
        var first = new AsteroidMiningSnapshot(19, 100, 90, 100, 1, 0.0000000000000000000000000001m, true, 3, 7, -1);
        var second = first with { Id = 20, YieldRemainder = 5499.9999999999999999999999999m };
        using var rows = new Godot.Collections.Array();
        rows.Resize(2 * AsteroidMiningCodec.Stride);
        AsteroidMiningCodec.Write(rows, 0, first);
        AsteroidMiningCodec.Write(rows, AsteroidMiningCodec.Stride, second);
        Assert.That(AsteroidMiningCodec.TryDecode(rows, 0, out var decoded), Is.True);
        Assert.That(decoded, Is.EqualTo(first));
        Assert.That(AsteroidMiningCodec.TryDecode(rows, AsteroidMiningCodec.Stride, out decoded), Is.True);
        Assert.That(decoded, Is.EqualTo(second));
        Assert.That(AsteroidMiningCodec.TryDecode(rows, -1, out _), Is.False);
        Assert.That(AsteroidMiningCodec.TryDecode(rows, rows.Count - 1, out _), Is.False);
        rows[AsteroidMiningCodec.RemainderFlags] = 29 << 16;
        Assert.That(AsteroidMiningCodec.TryDecode(rows, 0, out _), Is.False);
        rows[AsteroidMiningCodec.RemainderFlags] = 1;
        Assert.That(AsteroidMiningCodec.TryDecode(rows, 0, out _), Is.False);
    }

    [Test]
    public void ReusedMiningRowsEncodeAndDecodeWithoutManagedAllocations()
    {
        var state = new AsteroidMiningSnapshot(19, 100, 90, 100, 1, 1000.25m, true, 3, 7, -1);
        using var rows = Encode(state);
        for (var i = 0; i < 100; i++)
        {
            AsteroidMiningCodec.Write(rows, 0, state);
            AsteroidMiningCodec.TryDecode(rows, 0, out _);
        }
        var before = GC.GetAllocatedBytesForCurrentThread();
        var valid = true;
        for (var i = 0; i < 1000; i++)
        {
            AsteroidMiningCodec.Write(rows, 0, state);
            valid &= AsteroidMiningCodec.TryDecode(rows, 0, out var decoded) && decoded == state;
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(valid, Is.True);
        Assert.That(allocated, Is.Zero);
    }

    private static Godot.Collections.Array Encode(AsteroidMiningSnapshot state)
    {
        var rows = new Godot.Collections.Array();
        rows.Resize(AsteroidMiningCodec.Stride);
        AsteroidMiningCodec.Write(rows, 0, state);
        return rows;
    }
}
