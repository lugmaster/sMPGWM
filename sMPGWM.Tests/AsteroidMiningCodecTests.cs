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
        using var row = AsteroidMiningCodec.Encode(state);
        Assert.That(AsteroidMiningCodec.TryDecode(row, out var decoded), Is.True);
        Assert.That(decoded, Is.EqualTo(state));
        state = state with { CurrentHardness = 0, ProcessedThreshold = 10, Active = false, DepletionTick = 500 };
        using var depleted = AsteroidMiningCodec.Encode(state);
        Assert.That(AsteroidMiningCodec.TryDecode(depleted, out decoded), Is.True);
        Assert.That(decoded, Is.EqualTo(state));
    }

    [TestCase(0, 0)]
    [TestCase(3, -1)]
    [TestCase(4, 11)]
    [TestCase(7, 0)]
    [TestCase(8, 0)]
    public void InvalidIdentityAndMiningInvariantsAreRejected(int index, int invalid)
    {
        using var row = AsteroidMiningCodec.Encode(new(19, 100, 100, 0, 0, 0, true, 1, 1, -1));
        row[index] = invalid;
        Assert.That(AsteroidMiningCodec.TryDecode(row, out _), Is.False);
    }

    [Test]
    public void NonfiniteHardnessAndInvalidFractionAreRejected()
    {
        using var row = AsteroidMiningCodec.Encode(new(19, 100, 100, 0, 0, 0, true, 1, 1, -1));
        row[2] = double.NaN;
        Assert.That(AsteroidMiningCodec.TryDecode(row, out _), Is.False);
        row[2] = 100;
        row[5] = "5500";
        Assert.That(AsteroidMiningCodec.TryDecode(row, out _), Is.False);
    }
}
