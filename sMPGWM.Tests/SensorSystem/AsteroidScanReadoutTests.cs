using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.SensorSystem;

namespace sMPGWM.Tests.SensorSystem;

public sealed class AsteroidScanReadoutTests
{
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(65)]
    [TestCase(99.5)]
    [TestCase(100)]
    public void RemainingEstimateMatchesActualMiningAfterDifferentEarlierEfficiencies(double efficiency)
    {
        for (var resources = 0; resources <= 150; resources++)
        {
            for (var threshold = 0; threshold < 10; threshold++)
            {
                var state = new AsteroidMiningState(1, 100, resources);
                if (threshold > 0) state.Mine(threshold * 10, 1, 37.5, 0, _ => true);
                var expected = AsteroidScanReadout.RecoverableResources(state.Snapshot, efficiency);
                var actual = 0;
                while (state.Snapshot.Active)
                    state.Mine(10, 1, efficiency, 1, quantity => { actual += quantity; return true; });
                Assert.That(expected, Is.EqualTo(actual), $"Resources {resources}, threshold {threshold}");
            }
        }
    }

    [Test]
    public void BaseResourcePotentialTracksWeightedStagesIndependentlyOfEfficiency()
    {
        var efficient = new AsteroidMiningState(1, 100, 550);
        var inefficient = new AsteroidMiningState(2, 100, 550);
        efficient.Mine(50, 1, 100, 0, _ => true);
        inefficient.Mine(50, 1, 10, 0, _ => true);
        Assert.That(AsteroidScanReadout.RemainingResources(efficient.Snapshot), Is.EqualTo(400m));
        Assert.That(AsteroidScanReadout.RemainingResources(inefficient.Snapshot), Is.EqualTo(400m));
        Assert.That(AsteroidScanReadout.RecoverableResources(inefficient.Snapshot, 65), Is.EqualTo(260));
    }

    [Test]
    public void PartialStageDoesNotConsumeResourcesUntilItsThresholdAndDepletionReturnsZero()
    {
        var state = new AsteroidMiningState(1, 100, 1);
        state.Mine(5, 1, 65, 0, _ => true);
        Assert.That(AsteroidScanReadout.RemainingResources(state.Snapshot), Is.EqualTo(1m));
        state.Mine(100, 1, 65, 1, _ => true);
        Assert.That(state.Snapshot.YieldRemainder, Is.GreaterThan(0));
        Assert.That(AsteroidScanReadout.RemainingResources(state.Snapshot), Is.Zero);
        Assert.That(AsteroidScanReadout.RecoverableResources(state.Snapshot, 100), Is.Zero);
    }

    [Test]
    public void ZeroResourceAsteroidHasZeroPotentialAndRecoverableYield()
    {
        var snapshot = new AsteroidMiningState(1, 250, 0).Snapshot;
        Assert.That(AsteroidScanReadout.RemainingResources(snapshot), Is.Zero);
        Assert.That(AsteroidScanReadout.RecoverableResources(snapshot, 65), Is.Zero);
    }
}
