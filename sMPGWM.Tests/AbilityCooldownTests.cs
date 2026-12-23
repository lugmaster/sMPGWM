using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests;

public sealed class AbilityCooldownTests
{
    [Test]
    public void RestoredCooldownKeepsDeadlineAndPublishesExpiryOnAnIdleShip()
    {
        var definitions = GameplayTestData.Load();
        using var original = new ShipRuntime(100);
        original.InitializeResources();
        original.StartAbilityCooldown("raiseHealth", 180, 1);
        using var restored = new ShipRuntime(100);
        restored.RestoreState(original.CaptureState(), definitions);
        Assert.That(restored.IsAbilityOnCooldown("raiseHealth", new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 179), Is.True);
        Assert.That(restored.IsAbilityOnCooldown("raiseHealth", new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 180), Is.False);
        Assert.That(restored.IsAbilityOnCooldown("salvageDrones", new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 179), Is.False);
        var changed = 0;
        restored.Changed += () => changed++;
        restored.AdvanceResources(179);
        var before = changed;
        restored.AdvanceResources(180);
        Assert.That(changed, Is.GreaterThan(before));
        Assert.That(restored.AbilityCooldowns, Is.Empty);
    }

    [TestCase(0, 0)]
    [TestCase(250, 15)]
    public void EnemyUsesOwnMillisecondsAndPaysPerSuccessfulCast(double milliseconds, long ticks)
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "enemies.yml") return;
            document["Enemies"]![0]!["EnergyStorage"] = 20;
            document["Enemies"]![0]!["Abilities"] = new JArray(new JObject
            {
                ["AbilityId"] = "shieldCapacityBoost", ["CooldownMs"] = milliseconds,
                ["Costs"] = new JArray(new JObject { ["StatId"] = "energy_storage", ["Amount"] = 8 })
            });
        });
        using var runtime = new AbilityRuntime(data);
        using var caster = new ShipRuntime(data.Ships.GetById("alien_fighter"));
        caster.InitializeResources();
        var context = new AbilityActivationContext(caster, caster, 0);
        Assert.That(runtime.Activate("raiseHealth", context, 1), Is.EqualTo(AbilityActivationResult.AbilityNotGranted));
        Assert.That(runtime.Activate("shieldCapacityBoost", context with { DistanceSquared = 999999 }, 1),
            Is.EqualTo(AbilityActivationResult.OutOfRange));
        Assert.That(caster.AbilityCooldowns, Is.Empty);
        Assert.That(caster.Energy.Current, Is.EqualTo(20));
        Assert.That(runtime.Activate("shieldCapacityBoost", context, 10), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(caster.Energy.Current, Is.EqualTo(12));
        if (ticks > 0)
            Assert.That(runtime.Activate("shieldCapacityBoost", context, 10 + ticks - 1), Is.EqualTo(AbilityActivationResult.OnCooldown));
        Assert.That(runtime.Activate("shieldCapacityBoost", context, 10 + ticks), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(runtime.Activate("shieldCapacityBoost", context, 10 + ticks * 2), Is.EqualTo(AbilityActivationResult.InsufficientEnergy));
        Assert.That(caster.Energy.Current, Is.EqualTo(4));
        Assert.That(caster.IsEnemyAbilityOnCooldown("shieldCapacityBoost", 10 + ticks * 2), Is.False);
    }

    [Test]
    public void RejectedActivationDoesNotStartCooldownAndObserversSeeCommittedCooldown()
    {
        var data = GameplayTestData.Load();
        using var runtime = new AbilityRuntime(data);
        using var caster = ShipRuntimeFixture.WithShield(100, 40);
        using var target = ShipRuntimeFixture.WithShield(100, 40);
        var context = new AbilityActivationContext(caster, target, 0);
        Assert.That(runtime.Cast("shieldCapacityBoost", context, 100, 1000), Is.EqualTo(AbilityActivationResult.TargetIsNotALivingAlly));
        Assert.That(caster.Deadline("shieldCapacityBoost", 1) > 100, Is.False);
        caster.SetFaction(1);
        target.SetFaction(1);
        var nested = AbilityActivationResult.Accepted;
        target.Changed += () => nested = runtime.Cast("shieldCapacityBoost", context, 100, 1000);
        Assert.That(runtime.Cast("shieldCapacityBoost", context, 100, 1000), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(nested, Is.EqualTo(AbilityActivationResult.OnCooldown));
        Assert.That(runtime.Cast("shieldCapacityBoost", new(caster, caster, 0), 101, 1000), Is.EqualTo(AbilityActivationResult.OnCooldown));
    }

    [Test]
    public void CooldownRejectsUntilDeadlineAndIsIndependentPerCaster()
    {
        var data = GameplayTestData.Load();
        using var runtime = new AbilityRuntime(data);
        using var first = ShipRuntimeFixture.WithShield(100, 40);
        using var second = ShipRuntimeFixture.WithShield(100, 40);
        var context = new AbilityActivationContext(first, first, 0);
        Assert.That(runtime.Cast("shieldCapacityBoost", context, 100, 1000), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(runtime.Cast("shieldCapacityBoost", context, 159, 1000), Is.EqualTo(AbilityActivationResult.OnCooldown));
        Assert.That(runtime.Cast("shieldCapacityBoost", new(second, second, 0), 100, 1000), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(runtime.Cast("shieldCapacityBoost", context, 160, 1000), Is.EqualTo(AbilityActivationResult.Accepted));
    }
}
