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
            1000, 1000, 120, 0, 100) { HealthCapacity = health }, 1);
        ship.InitializeResources();
        return ship;
    }

    [TestCase(400, 280, 0)]
    [TestCase(280, 280, 0)]
    [TestCase(80, 80, 250)]
    [TestCase(0, 0, 350)]
    public void ProjectileShieldCostOnlyConsumesTheRawDamageNeededToBreakIt(double shield, double loss, double overflow)
    {
        using var ship = Create(shield, 100, 1000);
        var result = ship.ResolveDamage(new DamageRequest(350, .8, 1, 15));
        Assert.That(result.ShieldDamage, Is.EqualTo(loss));
        Assert.That(result.ShieldContact, Is.EqualTo(shield > 0));
        Assert.That(result.HealthDamage, Is.EqualTo(overflow * 100 / 185).Within(1e-10));
        Assert.That(ship.ResolvedShipStats.Armor, Is.EqualTo(100));
        Assert.That(ship.ShieldDowntimeDeadline, Is.EqualTo(shield > 0 && shield == loss ? 60 : 0));
    }

    [TestCase(50, 3, 0, 18.75, 0)]
    [TestCase(18.75, 3, 0, 18.75, 0)]
    [TestCase(10, 3, 0, 10, 5.25 * 100 / 103)]
    [TestCase(0, 3, 0, 0, 11.25 * 100 / 103)]
    [TestCase(0, 0, 0, 0, 11.25)]
    [TestCase(10, 100, 100, 10, 5.25)]
    public void PlasmaOnlyPenalizesDamageReachingTheHull(double shield, double armor, double penetration,
        double shieldLoss, double healthLoss)
    {
        using var ship = Create(shield, armor);
        var result = ship.ResolveDamage(new DamageRequest(15, 1.25, .75, penetration));
        Assert.That(result.ShieldDamage, Is.EqualTo(shieldLoss));
        Assert.That(result.HealthDamage, Is.EqualTo(healthLoss).Within(1e-10));
        Assert.That(result.ShieldContact, Is.EqualTo(shield > 0));
        Assert.That(ship.ShieldDowntimeDeadline, Is.EqualTo(shield > 0 && shield == shieldLoss ? 60 : 0));
    }

    [Test]
    public void FourPlasmaHitsBreakTheRechargingFighterShieldWithoutLeavingRoundingResidue()
    {
        var data = GameplayTestData.Load();
        using var ship = new ShipRuntime(data.Ships.GetById("alien_fighter"));
        ship.InitializeResources();
        var weapon = (WeaponItemDefinition)data.Items.GetById("plasma_mk1");
        var shot = WeaponValueResolver.Resolve(weapon, new StatsController()).DamageRequest;
        for (var tick = 0; tick <= 45; tick++)
        {
            ship.AdvanceResources(tick);
            if (tick % 15 == 0) ship.ResolveDamage(shot);
        }
        Assert.That(ship.Shield.Current, Is.Zero);
        Assert.That(ship.ShieldDowntimeDeadline, Is.EqualTo(165));
        Assert.That(ship.Health.Current, Is.EqualTo(75));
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

    [TestCase(0, -50, 100)]
    [TestCase(100, -50, 40)]
    [TestCase(100, 100, 100)]
    public void SignedPenetrationOnlyAffectsArmor(double armor, double penetration, double expected)
    {
        using var ship = Create(0, armor, 1000);
        var result = ship.ResolveDamage(new DamageRequest(100, .8, 1, penetration));
        Assert.That(result.HealthDamage, Is.EqualTo(expected).Within(1e-10));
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

    [TestCase(0, 1, 0)]
    [TestCase(double.PositiveInfinity, 1, 0)]
    [TestCase(1, 0, 0)]
    [TestCase(1, -1, 0)]
    [TestCase(1, double.NaN, 0)]
    [TestCase(1, double.PositiveInfinity, 0)]
    [TestCase(1, 1, double.NaN)]
    [TestCase(1, 1, 101)]
    public void InvalidInteractionCannotChangeTargetState(double shield, double hull, double penetration)
    {
        using var ship = Create(100);
        var revision = ship.Revision;
        Assert.Throws<ArgumentOutOfRangeException>(() => ship.ResolveDamage(new DamageRequest(10, shield, hull, penetration)));
        Assert.That(ship.Revision, Is.EqualTo(revision));
    }

    [TestCase(25, 20, 5, 100)]
    [TestCase(20, 20, 0, 100)]
    [TestCase(5, 20, 0, 85)]
    public void ShieldAbsorbsBeforeHealth(double shield, double damage, double expectedShield, double expectedHealth)
    {
        using var ship = Create(shield);
        Assert.That(ship.ApplyDamage(damage), Is.True);
        Assert.That(ship.Shield.Current, Is.EqualTo(expectedShield));
        Assert.That(ship.Health.Current, Is.EqualTo(expectedHealth));
        if (expectedShield == 0) Assert.That(ship.ShieldDowntimeDeadline, Is.EqualTo(60));
    }

    [TestCase(0, 15)]
    [TestCase(50, 10)]
    [TestCase(100, 7.5)]
    [TestCase(200, 5)]
    public void ArmorPreservesFractionalOverflow(double armor, double healthDamage)
    {
        using var ship = Create(5, armor);
        Assert.That(ship.ApplyDamage(20), Is.True);
        Assert.That(ship.Health.Current, Is.EqualTo(100 - healthDamage).Within(1e-10));
    }

    [TestCase(.8, 1, 15, 80)]
    [TestCase(1.25, .75, 0, 85)]
    public void UnavailableChargedShieldDoesNotAbsorbAndLaterHitsDoNotReportShield(
        double shieldMultiplier, double hullMultiplier, double penetration, double health)
    {
        using var ship = Create(5);
        var powered = ship.BaseStats;
        ship.ApplyConfiguration(powered with { EnergyProduction = 0, EnergyConsumption = 1 }, ship.InstalledShipConfiguration with { HasReactor = false });
        ship.CommitConfiguration(0);
        Assert.That(ship.ResolveDamage(new DamageRequest(20, shieldMultiplier, hullMultiplier, penetration)).ShieldContact, Is.False);
        Assert.That(ship.Shield.Current, Is.EqualTo(5));
        Assert.That(ship.Health.Current, Is.EqualTo(health));
        ship.ApplyTestStats(powered, 1);
        ship.CommitConfiguration(1);
        Assert.That(ship.ApplyDamage(5), Is.True);
        Assert.That(ship.ApplyDamage(1), Is.False);
        Assert.That(ship.Health.Current, Is.EqualTo(health - 1));
    }

    [Test]
    public void DeathOccursOnceAndStopsResourceAndActionAdmission()
    {
        using var ship = Create(5);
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
        Assert.That(ship.Energy.Current, Is.Zero);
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
        Assert.Throws<ArgumentOutOfRangeException>(() => ship.ApplyDamage(double.PositiveInfinity));
        Assert.That(ship.Revision, Is.EqualTo(revision));
    }
}
