using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests;

public sealed class WeaponEnergyTests
{
    [Test]
    public void ExactCostSpendsOnceAndFailurePreservesRevision()
    {
        using var runtime = new ShipRuntime();
        runtime.ApplyTestStats(new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 240, 0, 10), 1);
        runtime.InitializeResources();
        Assert.That(runtime.TrySpendEnergy(10), Is.True);
        Assert.That(runtime.TrySpendEnergy(4), Is.False);
        runtime.AdvanceResources(0);
        var revision = runtime.Revision;
        Assert.That(runtime.TrySpendEnergy(4), Is.True);
        Assert.That(runtime.Energy.Current, Is.Zero);
        Assert.That(runtime.Revision, Is.EqualTo(revision + 1));
        Assert.That(runtime.TrySpendEnergy(4), Is.False);
        Assert.That(runtime.Revision, Is.EqualTo(revision + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => runtime.TrySpendEnergy(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => runtime.TrySpendEnergy(double.NaN));
        Assert.That(runtime.Revision, Is.EqualTo(revision + 1));
        Assert.That(runtime.Energy.Current, Is.Zero);
    }
}
