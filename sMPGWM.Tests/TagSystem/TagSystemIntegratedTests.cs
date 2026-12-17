using sMPGWM.Scripts.TagSystem.Exceptions;

namespace sMPGWM.Tests.TagSystem;

public sealed class TagSystemIntegratedTests
{
    [Test]
    public void PoisonCleanseAndHealingQueriesRespectTheirDomains()
    {
        var registry = TagSystemFixtureFactory.CreateSmallGameplayRegistry();
        var conditions = registry.CreateTagSet(TagSystemFixtureFactory.EntityCondition);
        var effects = registry.CreateTagSet(TagSystemFixtureFactory.EffectClassification);
        var cleanse = registry.GetQueryId("query.effect.cleanse_poison_removal");
        var blocked = registry.GetQueryId("query.condition.dead_or_incurable");

        conditions.Add(registry.GetTagId("Condition.Poisoned"));
        effects.Add(registry.GetTagId("Effect.Damage.Poison.Dot"));
        Assert.That(effects.Matches(cleanse), Is.True);
        Assert.Throws<TagException>(() => conditions.Matches(cleanse));
        Assert.That(conditions.Matches(blocked), Is.False);

        conditions.Add(registry.GetTagId("Condition.Dead"));
        effects.Add(registry.GetTagId("Effect.Immunity.Poison"));
        Assert.That(conditions.Matches(blocked), Is.True);
        Assert.That(effects.Matches(cleanse), Is.False);
    }
}
