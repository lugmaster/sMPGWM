using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests;

public sealed class AbilityCooldownTests
{
    [TestCase(0, 0)]
    [TestCase(0.25, 15)]
    [TestCase(30, 1800)]
    public void EnemyUsesOwnCooldownAndIgnoresEnergyCost(double seconds, long ticks)
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "enemies.yml")
                document["Enemies"]![0]!["AbilityIds"] = new JArray(new JObject
                    { ["ability"] = "shieldCapacityBoost", ["cooldown"] = seconds });
            if (file != "ability_definitions.yml") return;
            var ability = GameplayTestData.Find((JArray)document["AbilityDefinitions"]!, "shieldCapacityBoost");
            ability["CooldownMs"] = 1000;
            ability["Costs"] = new JArray(new JObject { ["StatId"] = "energy_storage", ["Amount"] = 500 });
        });
        using var runtime = new AbilityRuntime(data);
        using var caster = new ShipRuntime(data.Ships.GetById("alien_fighter"));
        caster.InitializeResources();
        var context = new AbilityActivationContext(caster, caster, 0);
        Assert.That(runtime.Activate("revive", context, 1), Is.EqualTo(AbilityActivationResult.AbilityNotGranted));
        Assert.That(runtime.Activate("shieldCapacityBoost", context with { DistanceSquared = 999999 }, 1),
            Is.EqualTo(AbilityActivationResult.OutOfRange));
        Assert.That(caster.AbilityCooldowns, Is.Empty);
        Assert.That(runtime.Activate("shieldCapacityBoost", context, 10), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(caster.Energy, Is.EqualTo(default(ResourceState)));
        if (ticks > 0)
            Assert.That(runtime.Activate("shieldCapacityBoost", context, 10 + ticks - 1), Is.EqualTo(AbilityActivationResult.OnCooldown));
        Assert.That(runtime.Activate("shieldCapacityBoost", context, 10 + ticks), Is.EqualTo(AbilityActivationResult.Accepted));
    }

    [Test]
    public void RejectedActivationDoesNotStartCooldownAndObserversSeeCommittedCooldown()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "ability_definitions.yml")
                GameplayTestData.Find((JArray)document["AbilityDefinitions"]!, "shieldCapacityBoost")["CooldownMs"] = 1000;
        });
        using var runtime = new AbilityRuntime(data);
        using var caster = ShipRuntimeFixture.WithShield(100, 40);
        using var target = ShipRuntimeFixture.WithShield(100, 40);
        caster.AbilityGrants.SetSource("skill", new[] { "shieldCapacityBoost" });
        var context = new AbilityActivationContext(caster, target, 0);
        Assert.That(runtime.Activate("shieldCapacityBoost", context, 100), Is.EqualTo(AbilityActivationResult.TargetIsNotALivingAlly));
        Assert.That(runtime.IsOnCooldown(caster, "shieldCapacityBoost", 100), Is.False);
        caster.SetFaction(1);
        target.SetFaction(1);
        var nested = AbilityActivationResult.Accepted;
        target.Changed += () => nested = runtime.Activate("shieldCapacityBoost", context, 100);
        Assert.That(runtime.Activate("shieldCapacityBoost", context, 100), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(nested, Is.EqualTo(AbilityActivationResult.OnCooldown));
        Assert.That(runtime.Activate("shieldCapacityBoost", new(caster, caster, 0), 101), Is.EqualTo(AbilityActivationResult.OnCooldown));
    }

    [Test]
    public void CooldownRejectsUntilDeadlineAndIsIndependentPerCaster()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "ability_definitions.yml")
                GameplayTestData.Find((JArray)document["AbilityDefinitions"]!, "shieldCapacityBoost")["CooldownMs"] = 1000;
        });
        using var runtime = new AbilityRuntime(data);
        using var first = ShipRuntimeFixture.WithShield(100, 40);
        using var second = ShipRuntimeFixture.WithShield(100, 40);
        first.AbilityGrants.SetSource("skill", new[] { "shieldCapacityBoost" });
        second.AbilityGrants.SetSource("skill", new[] { "shieldCapacityBoost" });
        var context = new AbilityActivationContext(first, first, 0);
        Assert.That(runtime.Activate("shieldCapacityBoost", context, 100), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(runtime.Activate("shieldCapacityBoost", context, 159), Is.EqualTo(AbilityActivationResult.OnCooldown));
        Assert.That(runtime.Activate("shieldCapacityBoost", new(second, second, 0), 100), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(runtime.Activate("shieldCapacityBoost", context, 160), Is.EqualTo(AbilityActivationResult.Accepted));
    }
}
