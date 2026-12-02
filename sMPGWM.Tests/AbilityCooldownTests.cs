using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AbilitySystem;

namespace sMPGWM.Tests;

public sealed class AbilityCooldownTests
{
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
