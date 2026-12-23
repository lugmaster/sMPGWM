using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Tests;

public sealed class WeaponDamageTests
{
    [Test]
    public void DetailedResultReportsAbsorptionArmorAndLethalTransition()
    {
        using var ship = Create(5, 100);
        var result = ship.ResolveDamage(25);
        Assert.That(result.ShieldDamage, Is.EqualTo(5));
        Assert.That(result.HealthDamage, Is.EqualTo(10));
        Assert.That(result.ShieldContact, Is.True);
        Assert.That(result.Killed, Is.False);
        result = ship.ResolveDamage(1000);
        Assert.That(result.ShieldDamage, Is.Zero);
        Assert.That(result.HealthDamage, Is.EqualTo(90));
        Assert.That(result.Killed, Is.True);
        Assert.That(ship.ResolveDamage(1000), Is.EqualTo(default(sMPGWM.Scripts.CombatSystem.DamageResult)));
    }

    private static ShipRuntime Create(double shield, double armor = 0, double health = 100)
    {
        var ship = new ShipRuntime(health);
        ship.ApplyTestStats(new ResolvedShipStats(10, 20, 1, 1, 1, 10, armor, shield,
            1000, 2000, 1000, 120, 0, 100) { HealthCapacity = health }, 1);
        ship.InitializeResources();
        return ship;
    }

    [Test]
    public void ProjectileBreaksShieldThenPenetratesArmorOnSuccessiveHits()
    {
        using var ship = Create(360, 100, 1000);
        var shot = new DamageRequest(350, .8, 1, 15);
        Assert.That(ship.ResolveDamage(shot), Is.EqualTo(new DamageResult(280, 0, true, false)));
        Assert.That(ship.ShieldDowntimeDeadline, Is.Zero);
        var overflow = ship.ResolveDamage(shot);
        Assert.That(overflow.ShieldDamage, Is.EqualTo(80));
        Assert.That(overflow.HealthDamage, Is.EqualTo(250d * 100 / 185).Within(1e-10));
        Assert.That(ship.ShieldDowntimeDeadline, Is.EqualTo(60));
        var hull = ship.ResolveDamage(shot);
        Assert.That(hull.ShieldContact, Is.False);
        Assert.That(hull.HealthDamage, Is.EqualTo(350d * 100 / 185).Within(1e-10));
        Assert.That(ship.ResolvedShipStats.Armor, Is.EqualTo(100));
    }

    [Test]
    public void PlasmaOnlyPenalizesDamageReachingTheHull()
    {
        using var ship = Create(28.75, 3);
        var shot = new DamageRequest(15, 1.25, .75, 0);
        Assert.That(ship.ResolveDamage(shot), Is.EqualTo(new DamageResult(18.75, 0, true, false)));
        var overflow = ship.ResolveDamage(shot);
        Assert.That(overflow.ShieldDamage, Is.EqualTo(10));
        Assert.That(overflow.HealthDamage, Is.EqualTo(5.25 * 100 / 103).Within(1e-10));
        Assert.That(ship.ResolveDamage(new DamageRequest(15, 1.25, .75, 100)).HealthDamage, Is.EqualTo(11.25));
    }

    [TestCase(15, 7.5)]
    [TestCase(30, 0)]
    public void FourPlasmaHitsBreakTheRechargingFighterShieldWithoutLeavingRoundingResidue(int spacing, double hullDamage)
    {
        var data = GameplayTestData.Load();
        var fighter = data.Ships.GetById("alien_fighter");
        var enemy = fighter.Enemy!;
        // Four 18.75-point hits exactly consume 50 shield plus 25 points restored over 1.5 seconds.
        var stats = enemy.Stats with
        {
            Armor = 3, ShieldCapacity = 50, ShieldRegenerationPerSecond = 25 / 1.5, DownTime = 2000, EnergyProduction = 20
        };
        using var ship = new ShipRuntime(fighter with { Enemy = enemy with { Stats = stats } });
        ship.InitializeResources();
        ship.SetEnemyCombat(true);
        var health = ship.Health.Current;
        var weapon = (WeaponItemDefinition)data.Items.GetById("plasma_mk1") with { Damage = 15 };
        var shot = WeaponValueResolver.Resolve(weapon, new StatsController()).DamageRequest;
        var lastHit = 3 * spacing;
        for (var tick = 0; tick <= lastHit; tick++)
        {
            ship.AdvanceResources(tick);
            if (tick % spacing == 0) ship.ResolveDamage(shot);
        }
        Assert.That(ship.Shield.Current, Is.Zero);
        Assert.That(ship.ShieldDowntimeDeadline, Is.EqualTo(lastHit + 120));
        Assert.That(ship.Health.Current, Is.EqualTo(health - hullDamage * 100 / 103).Within(1e-10));
        Assert.That(ship.ResolveDamage(shot).HealthDamage, Is.EqualTo(11.25 * 100 / 103).Within(1e-10));
    }

    [Test]
    public void FractionalShieldRemainingIsPreserved()
    {
        using var ship = Create(18.75 + 1e-9);
        ship.ResolveDamage(new DamageRequest(15, 1.25, .75, 0));
        Assert.That(ship.Shield.Current, Is.EqualTo(1e-9).Within(1e-14));
        Assert.That(ship.ShieldProtectionAvailable, Is.True);
    }

    [Test]
    public void SignedPenetrationOnlyAffectsArmor()
    {
        using var armored = Create(0, 100, 1000);
        using var bare = Create(0, 0, 1000);
        var penalty = new DamageRequest(100, .8, 1, -50);
        Assert.That(bare.ResolveDamage(penalty).HealthDamage, Is.EqualTo(100));
        Assert.That(armored.ResolveDamage(penalty).HealthDamage, Is.EqualTo(40));
        Assert.That(armored.ResolveDamage(new DamageRequest(100, .8, 1, 100)).HealthDamage, Is.EqualTo(100));
    }

    [Test]
    public void LargeFiniteInputsRemainValidWhenShieldAndArmorProductsOverflow()
    {
        using var ship = Create(100, double.MaxValue);
        var result = ship.ResolveDamage(new DamageRequest(double.MaxValue, 2, 1, -100));
        Assert.That(result.ShieldDamage, Is.EqualTo(100));
        Assert.That(result.HealthDamage, Is.EqualTo(50).Within(1e-10));
    }

    [Test]
    public void StationUsesTheSameShieldCostWithNoArmor()
    {
        var definition = GameplayTestData.Load().SpaceStations.GetById("trading_station");
        var station = new SpaceStationRuntime(definition, 0);
        station.Damage(definition.ShieldCapacity - 80, 0);
        var result = station.Damage(new DamageRequest(350, .8, 1, 15), 0);
        Assert.That(result, Is.EqualTo(new DamageResult(80, 250, true, false)));
        Assert.That(station.ShieldDowntimeRemaining, Is.EqualTo(definition.DownTime / 1000));
        Assert.That(station.Damage(new DamageRequest(350, .8, 1, 15), 0).HealthDamage, Is.EqualTo(350));
    }

    [Test]
    public void PlasmaPenalizesStationHullDamageOnShieldBreakAndDuringDowntime()
    {
        var definition = GameplayTestData.Load().SpaceStations.GetById("trading_station");
        var station = new SpaceStationRuntime(definition, 0);
        station.Damage(definition.ShieldCapacity - 10, 0);
        var shot = new DamageRequest(15, 1.25, .75, 0);
        Assert.That(station.Damage(shot, 0), Is.EqualTo(new DamageResult(10, 5.25, true, false)));
        Assert.That(station.Damage(shot, 0), Is.EqualTo(new DamageResult(0, 11.25, false, false)));
    }

    [Test]
    public void ChargedShieldOnlyProtectsWhenPoweredAndUntilDepleted()
    {
        using var ship = Create(5);
        var powered = ship.BaseStats;
        Assert.That(ship.TrySpendEnergy(ship.Energy.Current), Is.True);
        ship.ApplyConfiguration(powered with { EnergyProduction = 0, EnergyConsumption = 1 }, ship.InstalledShipConfiguration with { HasReactor = false });
        ship.CommitConfiguration(0);
        Assert.That(ship.ResolveDamage(new DamageRequest(20, 1.25, .75, 0)).ShieldContact, Is.False);
        Assert.That(ship.Shield.Current, Is.EqualTo(5));
        Assert.That(ship.Health.Current, Is.EqualTo(85));
        ship.ApplyTestStats(powered, 1);
        ship.CommitConfiguration(1);
        Assert.That(ship.ShieldProtectionAvailable, Is.False);
        ship.AdvanceResources(1);
        Assert.That(ship.Energy.Current, Is.EqualTo(2));
        Assert.That(ship.ApplyDamage(2), Is.True);
        Assert.That(ship.Shield.Current, Is.EqualTo(3));
        Assert.That(ship.ApplyDamage(3), Is.True);
        Assert.That(ship.Shield.Current, Is.Zero);
        Assert.That(ship.ApplyDamage(1), Is.False);
        Assert.That(ship.Health.Current, Is.EqualTo(84));
    }

    [Test]
    public void DeathOccursOnceAndStopsResourceAndActionAdmission()
    {
        using var ship = Create(5);
        Assert.That(ship.TrySpendEnergy(5), Is.True);
        var remaining = ship.Energy.Current;
        ship.SetAfterburner(true);
        var revision = ship.Revision;
        Assert.That(ship.ApplyDamage(1000), Is.True);
        Assert.That(ship.IsAlive, Is.False);
        Assert.That(ship.MovementAvailable, Is.False);
        Assert.That(ship.WeaponsAvailable, Is.False);
        Assert.That(ship.AfterburnerActive, Is.False);
        Assert.That(ship.Revision, Is.EqualTo(revision + 1));
        revision = ship.Revision;
        Assert.That(ship.ApplyDamage(1000), Is.False);
        Assert.That(ship.Revision, Is.EqualTo(revision));
        Assert.That(ship.AdvanceResources(100), Is.False);
        Assert.That(ship.Shield.Current, Is.Zero);
        Assert.That(ship.Energy.Current, Is.EqualTo(remaining));
        ship.SetAfterburner(true);
        Assert.That(ship.AfterburnerActive, Is.False);
        Assert.Throws<InvalidOperationException>(() => ship.SetHealthCurrent(1));
        Assert.Throws<InvalidOperationException>(() => ship.SetCondition(GameplayTestData.Load().Conditions.GetById("dead"), false));
        Assert.That(ship.Revision, Is.EqualTo(revision));
    }

    [Test]
    public void RestoredDeadStateRequiresZeroHealthAndNoImplicitRevival()
    {
        var definitions = GameplayTestData.Load();
        using var ship = new ShipRuntime(100);
        ship.InitializeResources();
        ship.ApplyDamage(100);
        var saved = ship.CaptureState();
        using var restored = new ShipRuntime(100);
        Assert.Throws<ArgumentException>(() => restored.RestoreState(saved with { HealthCurrent = 1 }, definitions));
        Assert.Throws<ArgumentException>(() => restored.RestoreState(saved with { Conditions = Array.Empty<string>() }, definitions));
        restored.RestoreState(saved, definitions);
        restored.InitializeResources();
        Assert.That(restored.IsAlive, Is.False);
        Assert.That(restored.Health.Current, Is.Zero);
    }

    [Test]
    public void ZeroDamageStillReportsShieldAndInvalidDamageCannotMutate()
    {
        using var ship = Create(5);
        var revision = ship.Revision;
        Assert.That(ship.ApplyDamage(0), Is.True);
        Assert.Throws<ArgumentOutOfRangeException>(() => ship.ApplyDamage(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ship.ApplyDamage(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => ship.ResolveDamage(new DamageRequest(10, 0, 1, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ship.ResolveDamage(new DamageRequest(10, 1, double.NaN, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ship.ResolveDamage(new DamageRequest(10, 1, 1, 101)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ship.ResolveDamage(new DamageRequest(10, 1, 1, double.NaN)));
        Assert.That(ship.Revision, Is.EqualTo(revision));
    }
}
