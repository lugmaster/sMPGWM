using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Tests;

public sealed class AsteroidMiningTests
{
    [Test]
    public void HundredOreAtSixtyFivePercentYieldsExactlySixtyFiveAcrossIncreasingShares()
    {
        var state = new AsteroidMiningState(1, 100, 100);
        var drops = new List<int>();
        for (var i = 0; i < 10; i++)
            Assert.That(state.Mine(20, 0.5, 65, i * 30, quantity => { drops.Add(quantity); return true; }), Is.True);
        Assert.That(drops, Is.EqualTo(new[] { 1, 2, 4, 4, 6, 7, 9, 9, 11, 12 }));
        var total = 0;
        foreach (var drop in drops) total += drop;
        Assert.That(total, Is.EqualTo(65));
        Assert.That(state.Snapshot.YieldRemainder, Is.Zero);
        Assert.That(state.Snapshot.Active, Is.False);
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(65)]
    [TestCase(99.5)]
    [TestCase(100)]
    public void FullHarvestEqualsFloorWithFractionalResourceShares(double efficiency)
    {
        for (var resources = 0; resources < 150; resources++)
        {
            var state = new AsteroidMiningState(1, 103, resources);
            var total = 0;
            for (var i = 0; i < 35; i++)
                state.Mine(6, 0.5, efficiency, i * 30, quantity => { Assert.That(quantity, Is.Positive); total += quantity; return true; });
            Assert.That(total, Is.EqualTo((int)Math.Floor(resources * efficiency / 100)));
            Assert.That(state.Snapshot.ProcessedThreshold, Is.EqualTo(10));
        }
    }

    [Test]
    public void ThresholdBoundaryAndActualPulseDuration()
    {
        var state = new AsteroidMiningState(1, 30, 550);
        var total = 0;
        Assert.That(state.Mine(6, 0.25, 100, 1, Store), Is.True);
        Assert.That(state.Snapshot.CurrentHardness, Is.EqualTo(28.5));
        Assert.That(total, Is.Zero);
        Assert.That(state.Mine(6, 0.25, 100, 16, Store), Is.True);
        Assert.That(state.Snapshot.CurrentHardness, Is.EqualTo(27));
        Assert.That(state.Snapshot.ProcessedThreshold, Is.EqualTo(1));
        Assert.That(total, Is.EqualTo(10));
        bool Store(int quantity) { total += quantity; return true; }
    }

    [Test]
    public void OverkillCrossesEveryThresholdOnlyOnceForSimultaneousMiners()
    {
        var state = new AsteroidMiningState(1, 100, 100);
        var total = 0;
        Assert.That(state.Mine(1000, 0.5, 65, 30, Store), Is.True);
        Assert.That(state.Mine(1000, 0.5, 100, 30, Store), Is.False);
        Assert.That(state.Snapshot.CurrentHardness, Is.Zero);
        Assert.That(state.Snapshot.ProcessedThreshold, Is.EqualTo(10));
        Assert.That(total, Is.EqualTo(65));
        bool Store(int quantity) { total += quantity; return true; }
    }

    [Test]
    public void MixedEfficienciesRemainAttachedToCrossedShares()
    {
        var state = new AsteroidMiningState(1, 100, 100);
        var total = 0;
        state.Mine(100, 0.5, 65, 0, Store);
        var first = state.Snapshot;
        state.Mine(100, 0.5, 100, 30, Store);
        Assert.That(first.ProcessedThreshold, Is.EqualTo(5));
        Assert.That(first.YieldRemainder, Is.EqualTo(4000m));
        Assert.That(total, Is.EqualTo(90));
        Assert.That(state.Snapshot.YieldRemainder, Is.EqualTo(2500m));
        bool Store(int quantity) { total += quantity; return true; }
    }

    [Test]
    public void FailedStorageLeavesHardnessThresholdsAndRemainderUntouched()
    {
        var state = new AsteroidMiningState(1, 100, 100);
        var before = state.Snapshot;
        Assert.That(state.Mine(1000, 0.5, 65, 0, _ => false), Is.False);
        Assert.That(state.Snapshot, Is.EqualTo(before));
        var total = 0;
        Assert.That(state.Mine(1000, 0.5, 65, 30, quantity => { total += quantity; return true; }), Is.True);
        Assert.That(total, Is.EqualTo(65));
    }

    [Test]
    public void SmallZeroSharesDoNotCreateItemsAndFinalFractionIsLost()
    {
        var state = new AsteroidMiningState(1, 100, 1);
        var calls = 0;
        for (var tick = 0; tick < 10; tick++) state.Mine(20, 0.5, 65, tick, _ => { calls++; return true; });
        Assert.That(calls, Is.Zero);
        Assert.That(state.Snapshot.YieldRemainder, Is.EqualTo(3575));
        Assert.That(state.Snapshot.Active, Is.False);
    }

    [Test]
    public void RestorationRetainsDeadlineAndRespawnRejectsOldLifecycle()
    {
        var source = new AsteroidMiningState(1, 100, 100);
        source.Mine(1000, 0.5, 65, 40, _ => true);
        var saved = source.Snapshot;
        var restored = new AsteroidMiningState(saved);
        Assert.That(restored.Respawn(10839), Is.False);
        Assert.That(restored.Respawn(10840), Is.True);
        Assert.That(restored.Snapshot.Generation, Is.EqualTo(2));
        Assert.That(restored.Snapshot.CurrentHardness, Is.EqualTo(100));
        Assert.That(restored.Snapshot.InitialResourceAmount, Is.EqualTo(100));
        Assert.That(restored.Snapshot.ProcessedThreshold, Is.Zero);
        Assert.That(restored.Snapshot.YieldRemainder, Is.Zero);
        Assert.That(restored.Apply(saved with { Revision = 999 }), Is.False);
        Assert.That(restored.Apply(restored.Snapshot), Is.False);
    }

    [Test]
    public void InvalidContinuityCannotBeRestored()
    {
        var snapshot = new AsteroidMiningState(1, 100, 100).Snapshot;
        Assert.Throws<ArgumentException>(() => new AsteroidMiningState(snapshot with { CurrentHardness = double.NaN }));
        Assert.Throws<ArgumentException>(() => new AsteroidMiningState(snapshot with { ProcessedThreshold = 5 }));
        Assert.Throws<ArgumentException>(() => new AsteroidMiningState(snapshot with { Active = false }));
        Assert.Throws<ArgumentException>(() => new AsteroidMiningState(snapshot with { YieldRemainder = 5500 }));
    }
}
