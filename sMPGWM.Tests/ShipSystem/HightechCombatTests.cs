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
            1000, 1000, 65, 5, 100) { HealthCapacity = 100 }, 1);
        if (initialize)
        {
            ship.InitializeResources();
            ship.AdvanceResources(0);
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
    public void DamageWindowUsesActualHullLossAcrossTicksAndRestoration()
    {
        using var ship = Create(100);
        ship.StartCloak("cloak", 1, 40, 360, 1, null);
        ship.ResolveDamage(8);
        ship.ResolveDamage(4);
        Assert.That(ship.IsCloaked, Is.True);
        ship.AdvanceResources(30);
        ship.ResolveDamage(6);
        Assert.That(ship.IsCloaked, Is.True);
        var saved = ship.CaptureState();
        Assert.That(saved.CloakDamage, Has.Count.EqualTo(2));
        var catalogues = GameplayTestData.Load();
        using var invalid = Create(100, false);
        Assert.Throws<ArgumentException>(() => invalid.RestoreState(saved with { CloakAbilityId = "shieldBlock" }, catalogues));
        using var restored = Create(100, false);
        restored.RestoreState(saved, catalogues);
        restored.ResolveDamage(2);
        Assert.That(restored.IsCloaked, Is.False);
        Assert.That(restored.IsAbilityOnCooldown("cloak", new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 389), Is.True);
        Assert.That(restored.IsAbilityOnCooldown("cloak", new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 390), Is.False);
        ship.AdvanceResources(31);
        ship.ResolveDamage(2);
        Assert.That(ship.IsCloaked, Is.True);
        ship.ResolveDamage(12);
        Assert.That(ship.IsCloaked, Is.False);
        ship.AdvanceResources(391);
        ship.StartCloak("cloak", 391, 40, 360, 1, null);
        ship.ResolveDamage(2);
        Assert.That(ship.IsCloaked, Is.True);
        ship.ResolveDamage(1000);
        Assert.That(ship.IsCloaked, Is.False);
        Assert.That(ship.CaptureState().CloakDamage, Is.Empty);
    }

    [Test]
    public void BlockLastsEighteenStepsAndCoversHullOverflowAndSubsequentHits()
    {
        using var ship = Create(100);
        ship.StartShieldBlock(1, 18, .7);
        var first = ship.ResolveDamage(100);
        Assert.That(first.ShieldDamage, Is.EqualTo(10));
        Assert.That(first.HealthDamage, Is.EqualTo(10).Within(1e-10));
        using var restored = Create(100, false);
        restored.RestoreState(ship.CaptureState(), GameplayTestData.Load());
        restored.AdvanceResources(18);
        Assert.That(restored.ResolveDamage(100).HealthDamage, Is.EqualTo(15).Within(1e-10));
        restored.AdvanceResources(19);
        Assert.That(restored.IsBlocking, Is.False);
        Assert.That(restored.ResolveDamage(100).HealthDamage, Is.EqualTo(50).Within(1e-10));
    }

    [TestCase(0d)]
    [TestCase(.5d)]
    public void OnlyAnAcceptedShotEndsCloak(double cost)
    {
        using var ship = Create();
        ship.StartCloak("cloak", 1, 40, 360, 1, null);
        var binding = new ShipWeaponController.Binding(1, new WeaponRuntimeState(3, 60), new(default, 1, 3, 60, 1),
            200, 0, cost, 0, 1, TargetCategories.Enemy, TargetCategories.None);
        Assert.That(ship.CommitShotAdmission(new(binding, 1, 50)), Is.False);
        Assert.That(ship.IsCloaked, Is.True);
        Assert.That(ship.CommitShotAdmission(new(binding, 1, cost)), Is.True);
        Assert.That(ship.IsCloaked, Is.False);
        Assert.That(ship.Energy.Current, Is.EqualTo(1 - cost));
    }

    [Test]
    public void CloakConfigNormalizesPercentAndRoundsTheWindowUpToPhysicsSteps()
    {
        Assert.That(GameConfig.ParseCloakDamage(10, 500), Is.EqualTo((.1, 30)));
        Assert.That(GameConfig.ParseCloakDamage(25, 501), Is.EqualTo((.25, 31)));
        Assert.Throws<InvalidOperationException>(() => GameConfig.ParseCloakDamage(0, 500));
        Assert.Throws<InvalidOperationException>(() => GameConfig.ParseCloakDamage(101, 500));
        Assert.Throws<InvalidOperationException>(() => GameConfig.ParseCloakDamage(10, double.NaN));
        Assert.Throws<InvalidOperationException>(() => GameConfig.ParseCloakDamage(10, 60001));
    }
}
