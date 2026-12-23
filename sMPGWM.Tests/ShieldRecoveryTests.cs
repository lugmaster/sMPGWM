using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests;

public sealed class ShieldRecoveryTests
{
    private static ShipRuntime Create(double production = 0, double cost = 1)
    {
        var ship = new ShipRuntime(100);
        ship.ApplyTestStats(new ResolvedShipStats(1, 1, 1, 1, 1, 1, 0, 60, 6, 12, 1000, production, 0, 100)
            { HealthCapacity = 100, EnergyPerShieldPoint = cost }, 1);
        ship.InitializeResources();
        return ship;
    }

    private static void Advance(ShipRuntime ship, int steps)
    {
        for (var i = 0; i < steps; i++) ship.AdvanceResources(ship.AuthoritativeTick + 1);
    }

    [Test]
    public void NormalRechargeSpendsOnlyTheActualPointsRestored()
    {
        using var ship = Create(cost: 2);
        ship.ResolveDamage(1.05);
        Assert.That(ship.ShieldRegenerationPerSecond, Is.EqualTo(6));
        Assert.That(ship.ShieldRechargeEnergyPerSecond, Is.EqualTo(12).Within(1e-10));
        Advance(ship, 60);
        Assert.That(ship.Shield.Current, Is.EqualTo(60));
        Assert.That(ship.Energy.Current, Is.EqualTo(97.9).Within(1e-9));
        Assert.That(ship.ShieldRechargeEnergyPerSecond, Is.Zero);
        Assert.That(ship.ShieldRecoveryRestored, Is.Null);
    }

    [Test]
    public void IncomingHitsDoNotExtendFreeRecoveryAndProgressSurvivesRestore()
    {
        using var ship = Create(production: 1);
        ship.ResolveDamage(60);
        Advance(ship, 59);
        Assert.That(ship.Energy.Current, Is.EqualTo(100));
        Assert.That(ship.ShieldRegenerationPerSecond, Is.Zero);
        Advance(ship, 150);
        Assert.That(ship.ShieldRegenerationPerSecond, Is.EqualTo(12));
        Assert.That(ship.ShieldRechargeEnergyPerSecond, Is.Zero);
        ship.ResolveDamage(20);
        Assert.That(ship.Shield.Current, Is.EqualTo(10).Within(1e-9));
        Assert.That(ship.ShieldRecoveryRestored, Is.EqualTo(30).Within(1e-9));
        var saved = ship.CaptureState();
        using var restored = new ShipRuntime(100);
        restored.ApplyTestStats(saved.BaseStats, 1);
        restored.RestoreState(saved, GameplayTestData.Load());
        Advance(restored, 150);
        Assert.That(restored.Shield.Current, Is.EqualTo(40).Within(1e-9));
        Assert.That(restored.Energy.Current, Is.EqualTo(100));
        Assert.That(restored.ShieldRecoveryRestored, Is.Null);
        Advance(restored, 60);
        Assert.That(restored.Shield.Current, Is.EqualTo(46).Within(1e-9));
        Assert.That(restored.Energy.Current, Is.EqualTo(95).Within(1e-9));
    }

    [TestCase(10)]
    [TestCase(11)]
    public void MissingSurplusAtDeadlineForfeitsRecoveryEvenWithStoredEnergy(double demand)
    {
        using var ship = Create(production: 10);
        ship.ApplyTestStats(ship.BaseStats with { EnergyConsumption = demand }, 1);
        ship.ResolveDamage(60);
        Advance(ship, 59);
        Assert.That(ship.ShieldRecoveryRestored, Is.Zero);
        Advance(ship, 1);
        Assert.That(ship.Energy.Current, Is.Positive);
        Assert.That(ship.ShieldRecoveryRestored, Is.Null);
        Assert.That(ship.ShieldRegenerationPerSecond, Is.Zero);
        Assert.That(ship.ShieldRechargeEnergyPerSecond, Is.Zero);
        Advance(ship, 30);
        Assert.That(ship.Shield.Current, Is.Zero);
        var stored = ship.Energy.Current;
        ship.ApplyTestStats(ship.BaseStats with { EnergyConsumption = 9 }, 1);
        Advance(ship, 60);
        Assert.That(ship.Shield.Current, Is.EqualTo(6).Within(1e-9));
        Assert.That(ship.Energy.Current, Is.EqualTo(stored - 5).Within(1e-9));
        ship.ResolveDamage(10);
        Advance(ship, 60);
        Assert.That(ship.ShieldRegenerationPerSecond, Is.EqualTo(12));
        Assert.That(ship.ShieldRechargeEnergyPerSecond, Is.Zero);
    }

    [Test]
    public void SurplusIsOnlyRequiredToStartRecoveryAndOnlyNormalPointsCostEnergy()
    {
        using var ship = Create(production: 1, cost: 2);
        ship.ResolveDamage(60);
        Advance(ship, 59);
        ship.ApplyTestStats(ship.BaseStats with { EnergyProduction = .01 }, 1);
        Advance(ship, 1);
        Assert.That(ship.Shield.Current, Is.EqualTo(.2).Within(1e-9));
        ship.ApplyTestStats(ship.BaseStats with { EnergyConsumption = 1.01 }, 1);
        Advance(ship, 298);
        ship.ResolveDamage(5);
        ship.SetShieldCurrent(ship.Shield.Current + .1);
        var energy = ship.Energy.Current;
        Advance(ship, 1);
        Assert.That(ship.ShieldRecoveryRestored, Is.Null);
        Assert.That(ship.Shield.Current, Is.EqualTo(55.05).Within(1e-9));
        Assert.That(ship.Energy.Current, Is.EqualTo(energy - 1d / 60 - .05 * 2).Within(1e-9));
    }

    [Test]
    public void RecoveryFollowsCurrentCapacityAndANewBreakRestartsIt()
    {
        using var ship = Create(production: 1, cost: 0);
        ship.ResolveDamage(60);
        Advance(ship, 59 + 100);
        ship.ResolveDamage(5);
        var source = new StatContributionSource(StatContributionKind.Player, 1);
        ship.SetStatModifiers(source, [new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, -30)]);
        Advance(ship, 50);
        Assert.That(ship.Shield.Current, Is.EqualTo(25).Within(1e-9));
        Assert.That(ship.ShieldRegenerationPerSecond, Is.EqualTo(6));
        ship.ResolveDamage(26);
        Advance(ship, 60);
        Assert.That(ship.ShieldRecoveryRestored, Is.EqualTo(.2).Within(1e-9));
        ship.ResolveDamage(1);
        Assert.That(ship.ShieldRecoveryRestored, Is.Zero);
        Assert.That(ship.ShieldDowntimeDeadline, Is.EqualTo(ship.AuthoritativeTick + 60));
        Assert.That(ship.Energy.Current, Is.EqualTo(100));
    }

    [Test]
    public void EmptyBatteryDisablesProtectionAndDrainsTheShieldWithoutAPassiveDeficit()
    {
        using var ship = Create();
        Assert.That(ship.TrySpendEnergy(100), Is.True);
        Assert.That(ship.ShieldProtectionAvailable, Is.False);
        Assert.That(ship.WeaponsAvailable, Is.False);
        Advance(ship, 30);
        Assert.That(ship.Shield.Current, Is.EqualTo(30).Within(1e-9));
        Advance(ship, 30);
        Assert.That(ship.Shield.Current, Is.Zero);
        Assert.That(ship.ShieldDowntimeDeadline, Is.EqualTo(ship.AuthoritativeTick + 60));
        Assert.That(ship.ShieldRecoveryRestored, Is.Zero);
    }

    [Test]
    public void FirstPositiveChargeRestoresPowerToWeaponsAndShield()
    {
        using var ship = Create(60);
        Assert.That(ship.TrySpendEnergy(100), Is.True);
        Assert.That(ship.ShieldProtectionAvailable, Is.False);
        Assert.That(ship.WeaponsAvailable, Is.False);
        Advance(ship, 1);
        Assert.That(ship.Energy.Current, Is.EqualTo(1));
        Assert.That(ship.ShieldProtectionAvailable, Is.True);
        Assert.That(ship.WeaponsAvailable, Is.True);
        Assert.That(ship.Shield.Current, Is.EqualTo(60));
    }

    [Test]
    public void EnemyEnergyCanBeReducedByInfectionAndDrainedDuringCombat()
    {
        var data = GameplayTestData.Load();
        using var enemy = new ShipRuntime(data.Ships.GetById("alien_fighter"));
        enemy.InitializeResources();
        enemy.SetFaction(2);
        enemy.SetEnemyCombat(true);
        using var caster = Create();
        caster.SetFaction(1);
        using var runtime = new AbilityRuntime(data);
        var production = enemy.ResolvedShipStats.EnergyProduction;
        Assert.That(runtime.Cast("infection", new(caster, enemy, 100), 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(enemy.ResolvedShipStats.EnergyProduction, Is.EqualTo(production * .95).Within(1e-9));
        Assert.That(enemy.TrySpendEnergy(enemy.Energy.Current), Is.True);
        Assert.That(enemy.WeaponsAvailable, Is.False);
        Assert.That(enemy.ShieldProtectionAvailable, Is.False);
        Advance(enemy, 10);
        Assert.That(enemy.WeaponsAvailable, Is.True);
        Assert.That(enemy.ShieldProtectionAvailable, Is.True);
    }
}
