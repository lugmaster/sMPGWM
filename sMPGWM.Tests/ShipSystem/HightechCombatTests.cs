using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Tests.ShipSystem;

public sealed class HightechCombatTests
{
    private static ShipRuntime Create(double armor = 0, bool initialize = true)
    {
        var ship = new ShipRuntime(100);
        ship.ApplyTestStats(new ResolvedShipStats(100, 150, 1, 1, 1, 100, armor, 10,
            10, 20, 1000, 65, 5, 100) { HealthCapacity = 100 }, 1);
        if (initialize)
        {
            ship.InitializeResources();
            ship.TrySpendEnergy(99);
        }
        return ship;
    }

    [Test]
    public void CloakingPausesShieldWithoutDowntimeAndDropsBothTools()
    {
        using var ship = Create();
        ship.SetTools(true, true, 12);
        ship.SetShieldCurrent(0);
        Assert.That(ship.ShieldDowntimeDeadline, Is.Positive);
        ship.StartCloak("cloak", 0, 40, 360, 1, null);
        Assert.That(ship.IsCloaked, Is.True);
        Assert.That(ship.MiningActive || ship.RepairActive, Is.False);
        Assert.That(ship.EnergyConsumption, Is.EqualTo(45));
        Assert.That(ship.ShieldDowntimeDeadline, Is.Zero);
        Assert.That(ship.SetShieldCurrent(10), Is.False);
        for (var tick = 1; tick <= 420; tick++) ship.AdvanceResources(tick);
        Assert.That(ship.IsCloaked, Is.True);
        Assert.That(ship.Shield.Current, Is.Zero);
        Assert.That(ship.IsAbilityOnCooldown("cloak", new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 420), Is.False);
        ship.Decloak(420);
        Assert.That(ship.EnergyConsumption, Is.EqualTo(5));
        Assert.That(ship.Shield.Current, Is.Zero);
        Assert.That(ship.IsAbilityOnCooldown("cloak", new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 779), Is.True);
        Assert.That(ship.IsAbilityOnCooldown("cloak", new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 780), Is.False);
        ship.AdvanceResources(421);
        Assert.That(ship.Shield.Current, Is.EqualTo(10d / 60).Within(1e-10));
        Assert.That(ship.ShieldProtectionAvailable, Is.True);
    }

    [Test]
    public void ReachingZeroEndsCloakEvenWhenRemovingItsDemandRestoresPower()
    {
        using var ship = Create();
        ship.StartCloak("cloak", 1, 120, 360, 1, null);
        ship.AdvanceResources(1);
        Assert.That(ship.Energy.Current, Is.Zero);
        Assert.That(ship.EnergyDepleted, Is.False);
        Assert.That(ship.IsCloaked, Is.False);
        Assert.That(ship.IsAbilityOnCooldown("cloak", new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 360), Is.True);
        Assert.That(ship.IsAbilityOnCooldown("cloak", new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 361), Is.False);
    }

    [Test]
    public void DamageRevealsAtExactlyNinetyTicksEvenAfterRestoration()
    {
        using var ship = Create(100);
        ship.StartCloak("cloak", 100, 40, 360, 1, null);
        Assert.That(ship.ResolveDamage(60).HealthDamage, Is.EqualTo(30));
        Assert.That(ship.IsCloaked, Is.True);
        ship.AdvanceResources(150);
        var saved = ship.CaptureState();
        var catalogues = GameplayTestData.Load();
        using var invalid = Create(100, false);
        Assert.Throws<ArgumentException>(() => invalid.RestoreState(saved with { CloakAbilityId = "shieldBlock" }, catalogues));
        Assert.Throws<ArgumentException>(() => invalid.RestoreState(saved with { AfterburnerActive = true }, catalogues));
        using var restored = Create(100, false);
        restored.RestoreState(saved, catalogues);
        restored.AdvanceResources(189);
        Assert.That(restored.ResolveDamage(60).HealthDamage, Is.EqualTo(30));
        Assert.That(restored.IsCloaked, Is.True);
        restored.AdvanceResources(190);
        restored.ResolveDamage(0);
        Assert.That(restored.IsCloaked, Is.True);
        Assert.That(restored.ResolveDamage(1).HealthDamage, Is.EqualTo(.5));
        Assert.That(restored.IsCloaked, Is.False);
        Assert.That(restored.EnergyConsumption, Is.EqualTo(5));
        Assert.That(restored.Deadline("cloak", 1), Is.EqualTo(550));

        restored.AdvanceResources(550);
        restored.StartCloak("cloak", 550, 40, 360, 1, null);
        restored.ResolveDamage(1);
        Assert.That(restored.IsCloaked, Is.True);
        restored.ResolveDamage(1000);
        Assert.That(restored.IsAlive, Is.False);
        Assert.That(restored.IsCloaked, Is.False);
    }

    [Test]
    public void ExplosionUsesImpactTickEvenBeforeTargetsResourceStep()
    {
        var catalogues = GameplayTestData.Load();
        using var abilities = new AbilityRuntime(catalogues);
        using var ship = Create(100);
        ship.StartCloak("cloak", 1, 40, 360, 1, null);
        ship.AdvanceResources(90);
        abilities.Execute(ship, catalogues.Effects.GetById("physicalExplosionDamage"), 91, 1, null, 2);
        Assert.That(ship.IsAlive, Is.True);
        Assert.That(ship.IsCloaked, Is.False);
        Assert.That(ship.Deadline("cloak", 1), Is.EqualTo(451));
    }

    [Test]
    public void CloakCancelsBoostAndRejectsAfterburnerRequestsWithoutRevealing()
    {
        using var ship = Create();
        ship.SetAfterburner(true);
        Assert.That(ship.AfterburnerActive, Is.True);
        ship.StartCloak("cloak", 1, 40, 360, 1, null);
        Assert.That(ship.AfterburnerActive, Is.False);
        ship.AdvanceResources(91);
        var revision = ship.Revision;
        ship.SetAfterburner(true);
        Assert.That(ship.AfterburnerActive, Is.False);
        Assert.That(ship.IsCloaked, Is.True);
        Assert.That(ship.Revision, Is.EqualTo(revision));
        var state = ship.CaptureForSync();
        state.AfterburnerActive = true;
        Assert.Throws<ArgumentException>(() => ShipRuntime.ValidateSyncShape(state));
        var update = new ShipResourceUpdate(revision, 0, ship.Energy.Current, ship.ConfigurationRevision,
            91, 0, false, false, false, ship.Health.Current) { Hightech = ship.Hightech };
        Assert.That(ship.ValidResources(update), Is.True);
        Assert.That(ship.ValidResources(update with { Afterburner = true }), Is.False);
    }

    [Test]
    public void BlockCoversHullOverflowButStopsWhenTheShieldBreaks()
    {
        using var ship = Create(100);
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        Assert.That(abilities.Cast("shieldBlock", new(ship, ship, 0), 1), Is.EqualTo(AbilityActivationResult.Accepted));
        var first = ship.ResolveDamage(100);
        Assert.That(first.ShieldDamage, Is.EqualTo(10));
        Assert.That(first.HealthDamage, Is.EqualTo(10).Within(1e-10));
        Assert.That(ship.IsBlocking, Is.False);
        Assert.That(ship.ResolveDamage(100).HealthDamage, Is.EqualTo(50).Within(1e-10));
    }

    private static ShipWeaponController.Binding Weapon(double cost) =>
        new(1, new WeaponRuntimeState(3, 60), new(default, 1, 3, 60, 1),
            200, 0, cost, 0, 1, TargetCategories.Enemy, TargetCategories.None);

    [TestCase(0d)]
    [TestCase(.5d)]
    public void BlockRejectsPreparedAndHeldFireUntilReleased(double cost)
    {
        using var ship = Create();
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        var weapon = Weapon(cost);
        Assert.That(ship.PrepareShotAdmission(weapon, 1, true, out var pending), Is.True);
        Assert.That(abilities.Cast("shieldBlock", new(ship, ship, 0), 1), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.CommitShotAdmission(pending), Is.False);
        Assert.That(ship.PrepareShotAdmission(weapon, 2, true, out _), Is.False);
        Assert.That(weapon.State.Rounds, Is.EqualTo(3));
        Assert.That(ship.Energy.Current, Is.EqualTo(1));

        ship.StopShieldBlock();
        Assert.That(ship.PrepareShotAdmission(weapon, 3, true, out var resumed), Is.True);
        Assert.That(ship.CommitShotAdmission(resumed), Is.True);
        Assert.That(weapon.State.Rounds, Is.EqualTo(2));
        Assert.That(ship.Energy.Current, Is.EqualTo(1 - cost));
    }

    [TestCase(0d)]
    [TestCase(.5d)]
    public void OnlyAnAcceptedShotEndsCloak(double cost)
    {
        using var ship = Create();
        ship.StartCloak("cloak", 1, 40, 360, 1, null);
        var binding = Weapon(cost);
        Assert.That(ship.CommitShotAdmission(new(binding, 1, 50)), Is.False);
        Assert.That(ship.IsCloaked, Is.True);
        Assert.That(ship.CommitShotAdmission(new(binding, 1, cost)), Is.True);
        Assert.That(ship.IsCloaked, Is.False);
        Assert.That(ship.Energy.Current, Is.EqualTo(1 - cost));
    }

    [Test]
    public void CloakDamageGraceRoundsUpToPhysicsSteps()
    {
        Assert.That(GameConfig.ParseCloakDamageGrace(0), Is.Zero);
        Assert.That(GameConfig.ParseCloakDamageGrace(1500), Is.EqualTo(90));
        Assert.That(GameConfig.ParseCloakDamageGrace(1501), Is.EqualTo(91));
        Assert.Throws<InvalidOperationException>(() => GameConfig.ParseCloakDamageGrace(-1));
        Assert.Throws<InvalidOperationException>(() => GameConfig.ParseCloakDamageGrace(double.NaN));
        Assert.Throws<InvalidOperationException>(() => GameConfig.ParseCloakDamageGrace(60001));
    }
}
