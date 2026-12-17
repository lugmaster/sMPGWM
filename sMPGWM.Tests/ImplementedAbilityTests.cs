using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests;

public sealed class ImplementedAbilityTests
{
    private static ShipRuntime Ship()
    {
        var ship = ShipRuntimeFixture.WithCombatSystems();
        ship.SetFaction(1);
        return ship;
    }

    [Test]
    public void HealRestoresThirtyFiveHealthClampsAndRejectsIncurable()
    {
        var data = GameplayTestData.Load();
        using var abilities = new AbilityRuntime(data);
        using var caster = Ship();
        using var target = Ship();
        target.SetHealthCurrent(50);
        Assert.That(abilities.Cast("raiseHealth", new(caster, target, 0), 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(target.Health.Current, Is.EqualTo(85));
        Assert.That(abilities.Cast("raiseHealth", new(caster, target, 0), 180), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(target.Health.Current, Is.EqualTo(100));
        target.SetCondition(data.Conditions.GetById("incurable"), true);
        Assert.That(abilities.Cast("raiseHealth", new(caster, target, 0), 360), Is.EqualTo(AbilityActivationResult.BlockedByCondition));
        Assert.That(caster.IsAbilityOnCooldown("raiseHealth", new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 360), Is.False);
    }

    [Test]
    public void DisruptionBlocksSystemsAndAbilitiesUntilExpirationAndHonorsImmunity()
    {
        var data = GameplayTestData.Load();
        using var abilities = new AbilityRuntime(data);
        using var ship = Ship();
        using var caster = Ship();
        caster.SetFaction(2);
        Assert.That(abilities.Cast("disrupted", new(caster, caster, 0), 0), Is.EqualTo(AbilityActivationResult.TargetIsNotALivingHostile));
        Assert.That(abilities.Cast("disrupted", new(ship, caster, 601 * 601), 0), Is.EqualTo(AbilityActivationResult.OutOfRange));
        Assert.That(ship.MovementAvailable, Is.True);
        Assert.That(ship.WeaponsAvailable, Is.True);
        Assert.That(ship.ShieldProtectionAvailable, Is.True);
        Assert.That(abilities.Cast("disrupted", new(caster, ship, 0), 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.Conditions, Does.Contain("disrupted"));
        Assert.That(ship.MovementAvailable, Is.False);
        Assert.That(ship.WeaponsAvailable, Is.False);
        Assert.That(ship.ShieldProtectionAvailable, Is.False);
        Assert.That(abilities.Cast("raiseHealth", new(ship, ship, 0), 1), Is.EqualTo(AbilityActivationResult.BlockedByCondition));
        ship.Expire(89);
        Assert.That(ship.MovementAvailable, Is.False);
        ship.Expire(90);
        Assert.That(ship.Conditions, Does.Not.Contain("disrupted"));
        Assert.That(ship.MovementAvailable, Is.True);
        Assert.That(ship.WeaponsAvailable, Is.True);
        Assert.That(ship.ShieldProtectionAvailable, Is.True);
        ship.SetCondition(data.Conditions.GetById("disruptionImmune"), true);
        Assert.That(abilities.Cast("disrupted", new(caster, ship, 0), 180), Is.EqualTo(AbilityActivationResult.BlockedByCondition));
        ship.SetCondition(data.Conditions.GetById("disruptionImmune"), false);
        Assert.That(abilities.Cast("disrupted", new(caster, ship, 0), 180), Is.EqualTo(AbilityActivationResult.Accepted));
        ship.SetCondition(data.Conditions.GetById("disruptionImmune"), true);
        Assert.That(ship.Conditions, Does.Not.Contain("disrupted"));
        Assert.That(ship.MovementAvailable, Is.True);
    }

    [Test]
    public void FailSafePreventsOneLethalDamageResultWithoutEnteringDeath()
    {
        var data = GameplayTestData.Load();
        using var abilities = new AbilityRuntime(data);
        using var ship = Ship();
        Assert.That(abilities.Cast("onDeathFailSafe", new(ship, ship, 0), 0), Is.EqualTo(AbilityActivationResult.Accepted));
        ship.ResolveDamage(1000);
        Assert.That(ship.IsAlive, Is.True);
        Assert.That(ship.Health.Current, Is.EqualTo(10));
        Assert.That(ship.ActiveBehaviours, Is.Empty);
        ship.ResolveDamage(1000);
        Assert.That(ship.IsAlive, Is.False);
    }

    [Test]
    public void ExpiredFailSafeDoesNotPreventDeath()
    {
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var ship = Ship();
        Assert.That(abilities.Cast("onDeathFailSafe", new(ship, ship, 0), 0), Is.EqualTo(AbilityActivationResult.Accepted));
        ship.Expire(1200);
        ship.ResolveDamage(1000);
        Assert.That(ship.IsAlive, Is.False);
    }

    [Test]
    public void DefaultReviveProfileRequiresAnAlliedWreckAndRestoresFiftyHealth()
    {
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var caster = Ship();
        using var target = Ship();
        Assert.That(abilities.Cast("salvageDrones", new(caster, target, 0), 0), Is.EqualTo(AbilityActivationResult.TargetIsNotALivingAlly));
        target.ResolveDamage(1000);
        target.SetFaction(2);
        Assert.That(abilities.Cast("salvageDrones", new(caster, target, 0), 0), Is.EqualTo(AbilityActivationResult.TargetIsNotALivingAlly));
        target.SetFaction(1);
        Assert.That(abilities.Cast("salvageDrones", new(caster, target, 601 * 601), 0), Is.EqualTo(AbilityActivationResult.OutOfRange));
        Assert.That(abilities.Cast("salvageDrones", new(caster, target, 0), 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(target.IsAlive, Is.True);
        Assert.That(target.Health.Current, Is.EqualTo(50));
        Assert.That(target.Conditions, Does.Not.Contain("dead"));
    }

    [Test]
    public void EnergySurgeChangesProductionWithoutInstantlyRestoringEnergyAndSurvivesRestore()
    {
        var data = GameplayTestData.Load();
        using var abilities = new AbilityRuntime(data);
        using var ship = Ship();
        var stored = ship.Energy.Current;
        Assert.That(abilities.Cast("energyProductionSurge", new(ship, ship, 0), 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.ResolvedShipStats.EnergyProduction, Is.EqualTo(25));
        Assert.That(ship.Energy.Current, Is.EqualTo(stored));
        using var restored = new ShipRuntime(100);
        restored.ApplyConfiguration(ship.BaseStats, ship.InstalledShipConfiguration);
        restored.RestoreState(ship.CaptureState(), data);
        Assert.That(restored.ResolvedShipStats.EnergyProduction, Is.EqualTo(25));
        restored.Expire(149);
        Assert.That(restored.ResolvedShipStats.EnergyProduction, Is.EqualTo(25));
        restored.Expire(150);
        Assert.That(restored.ResolvedShipStats.EnergyProduction, Is.EqualTo(20));
        Assert.That(restored.IsAbilityOnCooldown("energyProductionSurge", new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 179), Is.True);
    }

    [Test]
    public void RestoredDisruptionExpiresAndRestoredFailSafeProtects()
    {
        var data = GameplayTestData.Load();
        using var abilities = new AbilityRuntime(data);
        using var ship = Ship();
        using var caster = Ship();
        caster.SetFaction(2);
        Assert.That(abilities.Cast("onDeathFailSafe", new(ship, ship, 0), 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(abilities.Cast("disrupted", new(caster, ship, 0), 0), Is.EqualTo(AbilityActivationResult.Accepted));
        using var restored = new ShipRuntime(100);
        restored.ApplyConfiguration(ship.BaseStats, ship.InstalledShipConfiguration);
        restored.RestoreState(ship.CaptureState(), data);
        Assert.That(restored.MovementAvailable, Is.False);
        restored.Expire(90);
        Assert.That(restored.MovementAvailable, Is.True);
        restored.ResolveDamage(1000);
        Assert.That(restored.Health.Current, Is.EqualTo(10));
        Assert.That(restored.IsAlive, Is.True);
    }
}
