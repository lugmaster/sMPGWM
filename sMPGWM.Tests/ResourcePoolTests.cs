using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests;

public sealed class ResourcePoolTests
{
    [Test]
    public void InvalidContributionCannotCorruptThePool()
    {
        var pool = new StatsController();
        pool.SetEquipment(new(0, 0, 0, 0, 0, 0, 0, 100, 5000, 0, 0, 0, 0, false, false, true, false, false));
        pool.SetSource(new(StatContributionKind.Effect, 1), [new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 50), new(ShipStat.ShieldCapacity, StatModifierOperation.Increased, 0)]);
        Assert.Throws<ArgumentOutOfRangeException>(() => pool.SetSource(new(StatContributionKind.Effect, 1), [new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, double.NaN), new(ShipStat.ShieldCapacity, StatModifierOperation.Increased, 0)]));
        Assert.Throws<InvalidOperationException>(() => pool.SetSource(new(StatContributionKind.Effect, 2), [new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 0), new(ShipStat.ShieldCapacity, StatModifierOperation.Increased, double.MaxValue)]));
        Assert.That(pool.Effective.ShieldCapacity, Is.EqualTo(150));

        Assert.That(pool.RemoveSource(new(StatContributionKind.Effect, 2)), Is.False);
    }

    [Test]
    public void ModifierInsertionOrderDoesNotChangeBaselineArithmetic()
    {
        var first = new StatsController();
        first.SetEquipment(new(0, 0, 0, 0, 0, 0, 0, 100, 5000, 0, 0, 0, 0, false, false, true, false, false));
        var second = new StatsController();
        second.SetEquipment(new(0, 0, 0, 0, 0, 0, 0, 100, 5000, 0, 0, 0, 0, false, false, true, false, false));
        first.SetSource(new(StatContributionKind.Effect, 1), [new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 20), new(ShipStat.ShieldCapacity, StatModifierOperation.Increased, .1)]);
        first.SetSource(new(StatContributionKind.Effect, 2), [new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 50), new(ShipStat.ShieldCapacity, StatModifierOperation.Increased, .2)]);
        second.SetSource(new(StatContributionKind.Effect, 2), [new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 50), new(ShipStat.ShieldCapacity, StatModifierOperation.Increased, .2)]);
        second.SetSource(new(StatContributionKind.Effect, 1), [new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 20), new(ShipStat.ShieldCapacity, StatModifierOperation.Increased, .1)]);
        Assert.That(first.Effective.ShieldCapacity, Is.EqualTo(221));
        Assert.That(second.Effective.ShieldCapacity, Is.EqualTo(first.Effective.ShieldCapacity));
    }

    [Test]
    public void ContributionsPreserveCurrentAndRemoveOnlyTheirOwner()
    {
        var pool = new StatsController();
        pool.SetEquipment(new(0, 0, 0, 0, 0, 0, 0, 100, 5000, 0, 0, 0, 0, false, false, true, false, false));
        pool.SetSource(new(StatContributionKind.Effect, 1), [new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 20), new(ShipStat.ShieldCapacity, StatModifierOperation.Increased, 0)]);
        pool.SetSource(new(StatContributionKind.Effect, 2), [new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 50), new(ShipStat.ShieldCapacity, StatModifierOperation.Increased, 0)]);
        Assert.That(pool.Effective.ShieldCapacity, Is.EqualTo(170));
        pool.SetSource(new(StatContributionKind.Effect, 2), [new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 50), new(ShipStat.ShieldCapacity, StatModifierOperation.Increased, 0)]);
        Assert.That(pool.Effective.ShieldCapacity, Is.EqualTo(170));
        pool.RemoveSource(new(StatContributionKind.Effect, 2));
        Assert.That(pool.Effective.ShieldCapacity, Is.EqualTo(120));

    }

    [Test]
    public void FractionsUseBaseAndCapacityReductionClampsCurrent()
    {
        var resource = new ResourcePool(100, 100);
        var pool = new StatsController();
        pool.SetEquipment(new(0, 0, 0, 0, 0, 0, 0, 100, 5000, 0, 0, 0, 0, false, false, true, false, false));
        pool.SetSource(new(StatContributionKind.Effect, 1), [new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 50), new(ShipStat.ShieldCapacity, StatModifierOperation.Increased, .2)]);
        Assert.That(pool.Effective.ShieldCapacity, Is.EqualTo(180));
        pool.SetSource(new(StatContributionKind.Effect, 2), [new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, -100), new(ShipStat.ShieldCapacity, StatModifierOperation.Increased, 0)]);
        resource.SetCapacity(pool.Effective.ShieldCapacity);
        Assert.That(resource.Current, Is.EqualTo(60));
        pool.RemoveSource(new(StatContributionKind.Effect, 2));
        resource.SetCapacity(pool.Effective.ShieldCapacity);
        Assert.That(resource.Current, Is.EqualTo(60));
    }
}
