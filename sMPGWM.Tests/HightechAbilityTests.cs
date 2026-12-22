using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests;

public sealed class HightechAbilityTests
{
    [Test]
    public void CloakChargesOnEntryAndStartsCooldownOnExit()
    {
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var ship = ShipRuntimeFixture.WithCombatSystems();
        var context = new AbilityActivationContext(ship, ship, 0);
        Assert.That(ship.TrySpendEnergy(100), Is.True);
        Assert.That(abilities.Cast("cloak", context, 1), Is.EqualTo(AbilityActivationResult.InsufficientEnergy));
        Assert.That(ship.Shield.Current, Is.EqualTo(50));
        Assert.That(ship.AbilityCooldowns, Is.Empty);

        Charge(ship);
        Assert.That(abilities.Cast("cloak", context, 401), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.IsCloaked, Is.True);
        Assert.That(ship.Energy.Current, Is.EqualTo(80));
        Assert.That(ship.EnergyConsumption, Is.EqualTo(45));
        Assert.That(ship.AbilityCooldowns, Is.Empty);
        Assert.That(abilities.Cast("shieldBlock", context, 402), Is.EqualTo(AbilityActivationResult.ShieldUnavailable));
        Assert.That(ship.IsCloaked, Is.True);
        Assert.That(abilities.Cast("cloak", context, 403), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.IsCloaked, Is.False);
        Assert.That(ship.Energy.Current, Is.EqualTo(80));
        Assert.That(ship.IsAbilityOnCooldown("cloak", new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 762), Is.True);
        Assert.That(ship.IsAbilityOnCooldown("cloak", new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 763), Is.False);
        Assert.That(ship.ShieldDowntimeDeadline, Is.Zero);
        ship.AdvanceResources(404);
        Assert.That(ship.Shield.Current, Is.GreaterThan(0));
    }

    [Test]
    public void AcceptedAbilityRevealsCasterDuringDamageGrace()
    {
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var ship = ShipRuntimeFixture.WithCombatSystems();
        var context = new AbilityActivationContext(ship, ship, 0);
        Charge(ship);
        Assert.That(abilities.Cast("cloak", context, 401), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(abilities.Cast("energyProductionSurge", context, 402), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.IsCloaked, Is.False);
        Assert.That(ship.Deadline("cloak", 1), Is.EqualTo(762));
    }

    [Test]
    public void BlockRequiresShieldsAndDrainsTheBatteryUntilEmpty()
    {
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var ship = ShipRuntimeFixture.WithCombatSystems();
        var context = new AbilityActivationContext(ship, ship, 0);
        Charge(ship);
        ship.SetShieldCurrent(0);
        Assert.That(abilities.Cast("shieldBlock", context, 401), Is.EqualTo(AbilityActivationResult.ShieldUnavailable));
        Assert.That(ship.AbilityCooldowns, Is.Empty);
        ship.AdvanceResources(402);
        Assert.That(abilities.Cast("shieldBlock", context, 403), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(abilities.Cast("shieldBlock", context, 404), Is.EqualTo(AbilityActivationResult.Busy));
        Assert.That(ship.Energy.Current, Is.EqualTo(100));
        Assert.That(ship.Hightech.BlockReduction, Is.EqualTo(.7));
        for (var tick = 404; tick <= 463; tick++) ship.AdvanceResources(tick);
        Assert.That(ship.Energy.Current, Is.EqualTo(75).Within(1e-9));
        Assert.That(ship.IsBlocking, Is.True);
        Assert.That(ship.WeaponsAvailable && ship.MovementAvailable, Is.True);
        for (var tick = 464; tick <= 643; tick++) ship.AdvanceResources(tick);
        Assert.That(ship.IsBlocking, Is.False);
        Assert.That(ship.Energy.Current, Is.Zero);
        Assert.That(ship.EnergyDepleted, Is.False);
        Assert.That(abilities.Cast("shieldBlock", context, 643), Is.EqualTo(AbilityActivationResult.InsufficientEnergy));
        ship.AdvanceResources(644);
        Assert.That(ship.IsBlocking, Is.False);
        Assert.That(ship.Energy.Current, Is.Positive);
    }

    [Test]
    public void BlockAddsToAnExistingPowerDeficitAndCancelsOnDisruption()
    {
        var definitions = GameplayTestData.Load();
        using var abilities = new AbilityRuntime(definitions);
        using var ship = ShipRuntimeFixture.WithCombatSystems();
        ship.SetTools(true, false, 20);
        var context = new AbilityActivationContext(ship, ship, 0);
        Assert.That(abilities.Cast("shieldBlock", context, 1), Is.EqualTo(AbilityActivationResult.Accepted));
        for (var tick = 1; tick <= 60; tick++) ship.AdvanceResources(tick);
        Assert.That(ship.Energy.Current, Is.EqualTo(70).Within(1e-9));
        ship.SetCondition(definitions.Conditions.GetById("disrupted"), true);
        Assert.That(ship.IsBlocking, Is.False);
        ship.SetCondition(definitions.Conditions.GetById("disrupted"), false);
        Assert.That(ship.IsBlocking, Is.False);
        Assert.That(abilities.Cast("shieldBlock", context, 61), Is.EqualTo(AbilityActivationResult.Accepted));
        ship.StopShieldBlock();
        ship.AdvanceResources(61);
        Assert.That(ship.Energy.Current, Is.EqualTo(70 - 5d / 60).Within(1e-9));
    }

    [Test]
    public void UnsupportedDestinationCannotSpendEnergyOrBreakCloak()
    {
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var ship = ShipRuntimeFixture.WithCombatSystems();
        var context = new AbilityActivationContext(ship, ship, 0);
        Charge(ship);
        Assert.That(abilities.Cast("cloak", context, 401), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(abilities.Cast("shortRangeTeleport", context, 402), Is.EqualTo(AbilityActivationResult.DestinationBlocked));
        Assert.That(ship.IsCloaked, Is.True);
        Assert.That(ship.Energy.Current, Is.EqualTo(80));
        Assert.That(ship.AbilityCooldowns, Is.Empty);
    }

    private static void Charge(ShipRuntime ship)
    {
        for (var tick = 1; tick <= 400; tick++) ship.AdvanceResources(tick);
    }
}
