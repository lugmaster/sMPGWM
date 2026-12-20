using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests;

public sealed class AbilityStackingPolicyTests
{
    [Test]
    public void OmittedPolicyGroupsAliasesByEffectAndKeepsIndependentTimers()
    {
        var data = GameplayTestData.Load(variants: true, edit: (file, document) =>
        {
            if (file != "ability_definitions.yml") return;
            var rows = (JArray)document["AbilityDefinitions"]!;
            foreach (var id in new[] { "shieldCapacityBoost", "shieldAlias", "shieldVariant" })
                GameplayTestData.Find(rows, id).Remove("StackingPolicy");
        });
        using var runtime = new AbilityRuntime(data);
        using var ship = ShipRuntimeFixture.WithCombatSystems();
        var self = new AbilityActivationContext(ship, ship, 0);
        Assert.That(runtime.Cast("shieldCapacityBoost", self, 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(runtime.Cast("shieldAlias", self, 20), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(runtime.Cast("shieldVariant", self, 30), Is.EqualTo(AbilityActivationResult.Accepted));
        var active = ship.ActiveBehaviours;
        Assert.That(active, Has.Count.EqualTo(3));
        Assert.That(active[0].Policy.Mode, Is.EqualTo(StackMode.IndependentStacks));
        Assert.That(active[0].Policy.MaxStacks, Is.EqualTo(ShipRuntime.MaxBehaviours));
        Assert.That(active[1].StackGroup, Is.EqualTo(active[0].StackGroup));
        Assert.That(active[2].StackGroup, Is.Not.EqualTo(active[0].StackGroup));
        ship.Expire(1800);
        Assert.That(active, Has.Count.EqualTo(1));
        Assert.That(active[0].Deadline, Is.EqualTo(1820));
    }

    [TestCase("IndependentStacks", 3, 320)]
    [TestCase("RefreshDuration", 2, 330)]
    [TestCase("Discard", 2, 310)]
    public void DuplicateRulesOnlyApplyWithinOneSourceCategory(string mode, int count, long deadline)
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "ability_definitions.yml") return;
            var row = GameplayTestData.Find((JArray)document["AbilityDefinitions"]!, "infection");
            var policy = new JObject { ["Mode"] = mode };
            if (mode == "IndependentStacks") policy["MaxStacks"] = 2;
            row["StackingPolicy"] = policy;
        });
        using var runtime = new AbilityRuntime(data);
        using var ship = ShipRuntimeFixture.WithCombatSystems();
        var ability = data.AbilityDefinitions.GetById("infection");
        var effect = data.Effects.GetById(ability.EffectId);
        AbilityActivationResult Infect(long tick, EffectSource source) =>
            runtime.Execute(ship, effect, tick, runtime.NextIdentity(), null, 2, sourceId: source, ability: ability);

        Assert.That(Infect(0, EffectSource.Runtime), Is.EqualTo(AbilityActivationResult.Accepted));
        var untouched = ship.ActiveBehaviours[0];
        Assert.That(Infect(10, EffectSource.Weapon), Is.EqualTo(AbilityActivationResult.Accepted));
        var repeat = mode == "Discard" ? AbilityActivationResult.BehaviourLimit : AbilityActivationResult.Accepted;
        Assert.That(Infect(20, EffectSource.Weapon), Is.EqualTo(repeat));
        Assert.That(Infect(30, EffectSource.Weapon), Is.EqualTo(repeat));
        Assert.That(ship.ActiveBehaviours, Has.Count.EqualTo(count));
        Assert.That(ship.ActiveBehaviours[0], Is.EqualTo(untouched));
        Assert.That(ship.ActiveBehaviours[1].Deadline, Is.EqualTo(deadline));
        Assert.That(runtime.Cast("purge", new(ship, ship, 0), 40), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.ActiveBehaviours, Has.Count.EqualTo(count - 1));
        foreach (var active in ship.ActiveBehaviours) Assert.That(active.SourceId, Is.EqualTo(EffectSource.Weapon));
        Assert.That(ship.ActiveBehaviours[0].Deadline, Is.EqualTo(deadline));
    }
}
