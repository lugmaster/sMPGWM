using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests;

public sealed class StatsControllerTests
{
    private static ResolvedShipStats Inputs => new(100, 150, 2, 50, 75, 10, 20, 100, 1000, 2000, 500,
        100, 20, 80) { AfterBurnerEnergyConsumption = 2.5, ShieldFlatModifier = 10 };

    [Test]
    public void SourcesComposeAcrossStatsAndReplacementRemovesPreviousModifiers()
    {
        var stats = new StatsController();
        stats.SetBaseStats(Inputs, RuntimeTestConfiguration.ForStats(Inputs));
        var item = new StatContributionSource(StatContributionKind.Equipment, 42);
        var pilot = new StatContributionSource(StatContributionKind.Player, 7);
        stats.SetSource(item, [new(ShipStat.Speed, StatModifierOperation.Flat, 20),
            new(ShipStat.ShieldCapacity, StatModifierOperation.Increased, .2)]);
        stats.SetSource(pilot, [new(ShipStat.Speed, StatModifierOperation.Increased, .1),
            new(ShipStat.Speed, StatModifierOperation.More, .5)]);
        Assert.That(stats.ResolvedShipStats.Speed, Is.EqualTo(198));
        Assert.That(stats.ResolvedShipStats.ShieldCapacity, Is.EqualTo(132));
        stats.SetSource(item, [new(ShipStat.EnergyStorage, StatModifierOperation.Flat, 20)]);
        Assert.That(stats.ResolvedShipStats.Speed, Is.EqualTo(165));
        Assert.That(stats.ResolvedShipStats.ShieldCapacity, Is.EqualTo(110));
        Assert.That(stats.ResolvedShipStats.EnergyStorage, Is.EqualTo(100));
        Assert.That(stats.RemoveSource(pilot), Is.True);
        Assert.That(stats.ResolvedShipStats.Speed, Is.EqualTo(100));
        Assert.That(stats.ResolvedShipStats.EnergyStorage, Is.EqualTo(100));
    }

    [Test]
    public void SourceAndModifierInsertionOrderAreCanonicalAndInputArraysAreCopied()
    {
        var first = new StatsController();
        var second = new StatsController();
        first.SetBaseStats(Inputs, RuntimeTestConfiguration.ForStats(Inputs));
        second.SetBaseStats(Inputs, RuntimeTestConfiguration.ForStats(Inputs));
        var item = new StatContributionSource(StatContributionKind.Equipment, 42);
        var pilot = new StatContributionSource(StatContributionKind.Player, 7);
        StatModifier[] modifiers = [new(ShipStat.Speed, StatModifierOperation.More, .1),
            new(ShipStat.Speed, StatModifierOperation.Increased, .2), new(ShipStat.Speed, StatModifierOperation.Flat, 20)];
        first.SetSource(pilot, [new(ShipStat.Speed, StatModifierOperation.Increased, .3)]);
        first.SetSource(item, modifiers);
        Array.Reverse(modifiers);
        second.SetSource(item, modifiers);
        second.SetSource(pilot, [new(ShipStat.Speed, StatModifierOperation.Increased, .3)]);
        Assert.That(first.ResolvedShipStats, Is.EqualTo(second.ResolvedShipStats));
        Assert.That(first.SetSource(item, modifiers), Is.False);
        modifiers[0] = new(ShipStat.Speed, StatModifierOperation.Flat, 5000);
        Assert.That(first.ResolvedShipStats, Is.EqualTo(second.ResolvedShipStats));
    }

    [Test]
    public void InvalidReplacementOrRemovalCannotChangeCurrentSources()
    {
        var stats = new StatsController();
        stats.SetBaseStats(Inputs, RuntimeTestConfiguration.ForStats(Inputs));
        var shield = new StatContributionSource(StatContributionKind.Equipment, 1);
        var pilot = new StatContributionSource(StatContributionKind.Player, 2);
        stats.SetSource(shield, [new(ShipStat.ShieldRegenerationPerSecond, StatModifierOperation.Flat, 20)]);
        stats.SetSource(pilot, [new(ShipStat.ShieldRegenerationPerSecond, StatModifierOperation.Flat, -1000)]);
        var before = stats.ResolvedShipStats;
        Assert.Throws<InvalidOperationException>(() => stats.RemoveSource(shield));
        Assert.Throws<InvalidOperationException>(() => stats.SetSource(shield,
            [new(ShipStat.Speed, StatModifierOperation.More, double.MaxValue)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => stats.SetSource(shield,
            [new(ShipStat.Speed, StatModifierOperation.Flat, double.NaN)]));
        Assert.That(stats.ResolvedShipStats, Is.EqualTo(before));
        Assert.That(stats.Explain(ShipStat.ShieldRegenerationPerSecond).Modifiers.Count, Is.EqualTo(2));
    }

    [Test]
    public void MissingComponentsGateModifiersWithoutRemovingTheirSources()
    {
        var stats = new StatsController();
        var source = new StatContributionSource(StatContributionKind.Player, 7);
        stats.SetSource(source, [new(ShipStat.Speed, StatModifierOperation.Flat, 20),
            new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 30)]);
        Assert.That(stats.ResolvedShipStats.Speed, Is.Zero);
        Assert.That(stats.Explain(ShipStat.Speed).Modifiers[0].Active, Is.False);
        stats.SetBaseStats(Inputs, RuntimeTestConfiguration.ForStats(Inputs));
        Assert.That(stats.ResolvedShipStats.Speed, Is.EqualTo(120));
        Assert.That(stats.ResolvedShipStats.ShieldCapacity, Is.EqualTo(140));
        Assert.That(stats.Explain(ShipStat.Speed).Modifiers[0].Active, Is.True);
    }

    [Test]
    public void EffectDisableAndBreakdownKeepOtherSourcesAndReportBaseShieldModifier()
    {
        var stats = new StatsController();
        stats.SetBaseStats(Inputs, RuntimeTestConfiguration.ForStats(Inputs));
        var player = new StatContributionSource(StatContributionKind.Player, 1);
        var effect = new StatContributionSource(StatContributionKind.Effect, 2);
        stats.SetSource(player, [new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 20)]);
        stats.SetSource(effect, [new(ShipStat.ShieldCapacity, StatModifierOperation.More, .5)]);
        Assert.That(stats.ResolvedShipStats.ShieldCapacity, Is.EqualTo(195));
        stats.SetEffectsEnabled(false);
        var breakdown = stats.Explain(ShipStat.ShieldCapacity);
        Assert.That(breakdown.BaseValue, Is.EqualTo(100));
        Assert.That(breakdown.BaseFlatModifier, Is.EqualTo(10));
        Assert.That(breakdown.EffectiveValue, Is.EqualTo(130));
        Assert.That(breakdown.Modifiers[0].Source, Is.EqualTo(effect));
        Assert.That(breakdown.Modifiers[0].Active, Is.False);
        Assert.That(breakdown.Modifiers[1].Source, Is.EqualTo(player));
        Assert.That(breakdown.Modifiers[1].Active, Is.True);
    }

    [Test]
    public void ConfirmedEffectsAreDisplayOnlyAndClearedOnAuthoritativeRestore()
    {
        var stats = new StatsController();
        stats.SetEffectsEnabled(false);
        var effective = Inputs with { ShieldCapacity = 150, ShieldFlatModifier = 0 };
        stats.Confirm(effective, RuntimeTestConfiguration.ForStats(effective));
        stats.ConfirmEffect(3, [new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 50),
            new(ShipStat.WeaponDamage, StatModifierOperation.Increased, .25)]);
        Assert.That(stats.Explain(ShipStat.ShieldCapacity).Modifiers[0].Active, Is.True);
        Assert.That(stats.ResolveWeaponValue(ShipStat.WeaponDamage, 100), Is.EqualTo(125));
        Assert.That(stats.Preview(effective), Is.EqualTo(effective));
        Assert.That(stats.CaptureSources(), Is.Empty);

        var prepared = new StatsController();
        prepared.SetBaseStats(Inputs, RuntimeTestConfiguration.ForStats(Inputs));
        stats.Restore(prepared);
        Assert.That(stats.Explain(ShipStat.ShieldCapacity).Modifiers, Is.Empty);
        Assert.That(stats.ResolveWeaponValue(ShipStat.WeaponDamage, 100), Is.EqualTo(100));
    }

    [Test]
    public void PreviewAndSnapshotRestoreDoNotMutateExistingValues()
    {
        var stats = new StatsController();
        stats.SetBaseStats(Inputs, RuntimeTestConfiguration.ForStats(Inputs));
        var player = new StatContributionSource(StatContributionKind.Player, 7);
        stats.SetSource(player, [new(ShipStat.Speed, StatModifierOperation.Increased, .2)]);
        stats.SetSource(new(StatContributionKind.Effect, 8), [new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 30)]);
        var captured = stats.CaptureSources(false);
        Assert.That(captured.Length, Is.EqualTo(1));
        Assert.That(stats.PreviewSource(player, ReadOnlySpan<StatModifier>.Empty).Speed, Is.EqualTo(100));
        Assert.That(stats.ResolvedShipStats.Speed, Is.EqualTo(120));
        var restored = new StatsController();
        restored.SetBaseStats(Inputs, RuntimeTestConfiguration.ForStats(Inputs));
        restored.RestoreSources(captured);
        Assert.That(restored.ResolvedShipStats.Speed, Is.EqualTo(120));
        Assert.That(restored.ResolvedShipStats.ShieldCapacity, Is.EqualTo(110));
        Assert.Throws<ArgumentException>(() => restored.RestoreSources([captured[0], captured[0]]));
        Assert.That(restored.ResolvedShipStats.Speed, Is.EqualTo(120));
        stats.RemoveSource(player);
        Assert.That(restored.ResolvedShipStats.Speed, Is.EqualTo(120));
    }

    [Test]
    public void CachedReadsPreviewsAndUnchangedSourcesAllocateNothing()
    {
        var stats = new StatsController();
        stats.SetBaseStats(Inputs, RuntimeTestConfiguration.ForStats(Inputs));
        var source = new StatContributionSource(StatContributionKind.Player, 7);
        StatModifier[] modifiers = [new(ShipStat.Speed, StatModifierOperation.Increased, .2)];
        stats.SetSource(source, modifiers);
        for (var i = 0; i < 100; i++)
        {
            stats.PreviewSource(source, modifiers);
            stats.SetSource(source, modifiers);
            stats.Preview(Inputs);
        }
        var before = GC.GetAllocatedBytesForCurrentThread();
        var speed = 0f;
        for (var i = 0; i < 1000; i++)
        {
            speed += stats.ResolvedShipStats.Speed;
            stats.PreviewSource(source, modifiers);
            stats.SetSource(source, modifiers);
            stats.Preview(Inputs);
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(speed, Is.EqualTo(120000));
        Assert.That(allocated, Is.Zero);
    }
}
