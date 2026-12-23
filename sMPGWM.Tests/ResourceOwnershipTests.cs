using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests;

public sealed class ResourceOwnershipTests
{
    [Test]
    public void BatteryIdentityPreservesChargeOnlyForTheSameItem()
    {
        var energy = new sMPGWM.Scripts.EnergySystem.EnergySystem();
        energy.Install(80, 1, false);
        energy.Reconcile(60, 1);
        Assert.That(energy.Current, Is.EqualTo(60));
        energy.Reconcile(100, 1);
        Assert.That(energy.Current, Is.EqualTo(60));
        energy.Reconcile(100, 2);
        Assert.That(energy.Current, Is.Zero);
        Assert.That(energy.BatteryIdentity, Is.EqualTo(2));
    }

    [Test]
    public void ReactorWithoutBatteryCanCoverExactContinuousDemand()
    {
        var energy = new sMPGWM.Scripts.EnergySystem.EnergySystem();
        energy.Advance(0, 20, 20, SimulationTiming.DeltaSeconds);
        Assert.That(energy.Depleted, Is.False);
        Assert.That(energy.Current, Is.Zero);
        Assert.That(energy.CanSpend(1), Is.False);
        energy.Advance(0, 0, 0, SimulationTiming.DeltaSeconds);
        Assert.That(energy.Depleted, Is.False);
    }

    [Test]
    public void ClampingChargeDoesNotStartOrReplaceShieldDowntime()
    {
        var shield = new sMPGWM.Scripts.ShieldSystem.ShieldSystem();
        var stats = new ResolvedShipStats(0, 0, 0, 0, 0, 0, 0, 100, 1000, 2000, 1000, 0, 0, 0);
        shield.Install(100, 0);
        shield.Reconcile(0);
        Assert.That(shield.DowntimeDeadline, Is.Zero);
        shield.Install(100, 0);
        shield.Change(0, stats, true, 5);
        Assert.That(shield.DowntimeDeadline, Is.EqualTo(65));
        shield.Reconcile(0);
        shield.Reconcile(100);
        Assert.That(shield.Recharge(stats, 64, SimulationTiming.DeltaSeconds), Is.EqualTo((0d, 0d)));
        Assert.That(shield.Current, Is.Zero);
        Assert.That(shield.DowntimeDeadline, Is.EqualTo(65));
        Assert.That(shield.Recharge(stats, 65, SimulationTiming.DeltaSeconds).Normal, Is.GreaterThan(0));
    }

    [Test]
    public void InstallingZeroValuedPropulsionStillChangesMovementConfiguration()
    {
        using var runtime = new ShipRuntime(100);
        runtime.InitializeResources();
        var before = runtime.ConfigurationRevision;
        runtime.ApplyConfiguration(runtime.BaseStats, new InstalledShipConfiguration(true, false, false, false, false));
        Assert.That(runtime.InstalledShipConfiguration.HasEngine, Is.True);
        Assert.That(runtime.ConfigurationRevision, Is.GreaterThan(before));
        Assert.That(runtime.MovementAvailable, Is.True);
        Assert.That(runtime.ResolvedShipStats.Speed, Is.Zero);
    }

    [Test]
    public void ShieldAbsorptionPrecedesArmorWithoutDoubleDamage()
    {
        using var runtime = new ShipRuntime(100);
        var stats = runtime.BaseStats with { Armor = 100, ShieldCapacity = 20, ShieldRegenerationPerSecond = 1000, ShieldRecoveryPerSecond = 2000 };
        runtime.ApplyConfiguration(stats, new InstalledShipConfiguration(false, true, true, false, false));
        runtime.InitializeResources();
        var result = runtime.ResolveDamage(60);
        Assert.That(runtime.Shield.Current, Is.Zero);
        Assert.That(runtime.Health.Current, Is.EqualTo(80));
        Assert.That(result.HealthDamage, Is.EqualTo(20));
    }
    [Test]
    public void UnchangedBatteryRetainsChargeAboveBaseCapacityWhenModifiersRemain()
    {
        using var runtime = new ShipRuntime(100);
        var stats = runtime.BaseStats with { EnergyStorage = 100, EnergyProduction = 200 };
        var configuration = new InstalledShipConfiguration(false, false, false, true, true, 1);
        runtime.ApplyConfiguration(stats, configuration);
        runtime.SetStatModifiers(new StatContributionSource(StatContributionKind.Equipment, 1),
            new[] { new StatModifier(ShipStat.EnergyStorage, StatModifierOperation.Flat, 100) });
        runtime.InitializeResources();
        for (var tick = 1; tick <= 60; tick++) runtime.AdvanceResources(new SimulationStep(tick));
        var charge = runtime.Energy.Current;
        Assert.That(charge, Is.GreaterThan(100));
        runtime.ApplyConfiguration(stats with { Mass = 2 }, configuration);
        Assert.That(runtime.Energy.Current, Is.EqualTo(charge));
    }

}
