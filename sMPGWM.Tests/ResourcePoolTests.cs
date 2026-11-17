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
        pool.SetBaseStats(new(0, 0, 0, 0, 0, 0, 0, 100, 5000, 0, 0, 0, 0), RuntimeTestConfiguration.ForStats(new(0, 0, 0, 0, 0, 0, 0, 100, 5000, 0, 0, 0, 0)));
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
        first.SetBaseStats(new(0, 0, 0, 0, 0, 0, 0, 100, 5000, 0, 0, 0, 0), RuntimeTestConfiguration.ForStats(new(0, 0, 0, 0, 0, 0, 0, 100, 5000, 0, 0, 0, 0)));
        var second = new StatsController();
        second.SetBaseStats(new(0, 0, 0, 0, 0, 0, 0, 100, 5000, 0, 0, 0, 0), RuntimeTestConfiguration.ForStats(new(0, 0, 0, 0, 0, 0, 0, 100, 5000, 0, 0, 0, 0)));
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
        pool.SetBaseStats(new(0, 0, 0, 0, 0, 0, 0, 100, 5000, 0, 0, 0, 0), RuntimeTestConfiguration.ForStats(new(0, 0, 0, 0, 0, 0, 0, 100, 5000, 0, 0, 0, 0)));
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
        using var ship = ShipRuntimeFixture.WithShield(100, 100);
        var first = new StatContributionSource(StatContributionKind.Player, 1);
        var second = new StatContributionSource(StatContributionKind.Player, 2);
        ship.SetStatModifiers(first, [new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 50),
            new(ShipStat.ShieldCapacity, StatModifierOperation.Increased, .2)]);
        Assert.That(ship.Shield.Capacity, Is.EqualTo(180));
        ship.SetStatModifiers(second, [new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, -100)]);
        Assert.That(ship.Shield.Current, Is.EqualTo(60));
        ship.RemoveStatModifiers(second);
        Assert.That(ship.Shield.Capacity, Is.EqualTo(180));
        Assert.That(ship.Shield.Current, Is.EqualTo(60));
    }
}
