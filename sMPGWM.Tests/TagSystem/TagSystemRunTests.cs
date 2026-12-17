using sMPGWM.Scripts.TagSystem.Exceptions;

namespace sMPGWM.Tests.TagSystem;

[TestFixture]
public class TagSystemRunTests
{
    [Test]
    public void AddingAndRemovingLeavesRebuildsOnlyTheAffectedAncestors()
    {
        var registry = TagSystemFixtureFactory.CreateSmallGameplayRegistry();
        var set = registry.CreateTagSet(TagSystemFixtureFactory.EffectClassification);
        var dot = registry.GetTagId("Effect.Damage.Poison.Dot");
        var thermal = registry.GetTagId("Effect.Damage.Thermal");
        var damage = registry.GetTagId("Effect.Damage");
        var poison = registry.GetTagId("Effect.Damage.Poison");

        Assert.That(set.TryHasDirect(dot, out var present), Is.True);
        Assert.That(present, Is.False);
        Assert.That(set.Add(dot), Is.True);
        Assert.That(set.Add(dot), Is.False);
        Assert.That(set.HasDirect(dot), Is.True);
        Assert.That(set.HasDirect(damage), Is.False);
        Assert.That(set.HasAllExpanded([damage, poison, dot]), Is.True);

        set.Add(thermal);
        Assert.That(set.Remove(dot), Is.True);
        Assert.That(set.Remove(dot), Is.False);
        Assert.That(set.TryRemove(dot), Is.False);
        Assert.That(set.HasExpanded(damage), Is.True);
        Assert.That(set.HasNoneExpanded([poison, dot]), Is.True);
        Assert.That(set.HasAllExpanded([damage, poison]), Is.False);
        Assert.That(set.HasNoneExpanded([damage, poison]), Is.False);

        set.Clear();
        Assert.That(set.DirectMask.ToArray(), Is.All.Zero);
        Assert.That(set.ExpandedMask.ToArray(), Is.All.Zero);
        Assert.That(set.HasAllExpanded([]), Is.True);
        Assert.That(set.HasNoneExpanded([]), Is.True);
    }

    [Test]
    public void RootsCategoriesAndForeignDomainsCannotBeAssigned()
    {
        var registry = TagSystemFixtureFactory.CreateSmallGameplayRegistry();
        var set = registry.CreateTagSet(TagSystemFixtureFactory.EffectClassification);
        foreach (var name in new[] { "Effect", "Effect.Damage", "Condition.Dead" })
        {
            var id = registry.GetTagId(name);
            Assert.Throws<TagException>(() => set.Add(id), name);
            Assert.That(set.TryAdd(id), Is.False, name);
        }
        var dead = registry.GetTagId("Condition.Dead");
        Assert.Throws<TagException>(() => set.HasExpanded(dead));
        Assert.That(set.TryHasExpanded(dead, out var expanded), Is.False);
        Assert.That(expanded, Is.False);
        Assert.That(set.TryHasDirect(dead, out var direct), Is.False);
        Assert.That(direct, Is.False);

        var conditionSet = registry.CreateTagSet(TagSystemFixtureFactory.EntityCondition);
        var query = registry.GetQuery(registry.GetQueryId("query.effect.is_damage"));
        Assert.Throws<TagException>(() => conditionSet.Matches(query));
        Assert.That(conditionSet.TryMatches(query, out var matches), Is.False);
        Assert.That(matches, Is.False);
    }

    [Test]
    public void ExpandedDamageMatchesChildrenButImmunityBlocksCleansing()
    {
        var registry = TagSystemFixtureFactory.CreateSmallGameplayRegistry();
        var set = registry.CreateTagSet(TagSystemFixtureFactory.EffectClassification);
        var cleanse = registry.GetQueryId("query.effect.cleanse_poison_removal");
        var compiled = registry.GetQuery(cleanse);

        Assert.That(set.Matches(compiled), Is.False);
        set.Add(registry.GetTagId("Effect.Damage.Poison.Dot"));
        Assert.That(set.Matches(registry.GetQueryId("query.effect.is_damage")), Is.True);
        Assert.That(set.Matches(registry.GetQueryId("query.effect.exact_damage")), Is.False);
        Assert.That(set.Matches(cleanse), Is.True);
        Assert.That(set.Matches(compiled), Is.True);
        set.Add(registry.GetTagId("Effect.Immunity.Poison"));
        Assert.That(set.Matches(compiled), Is.False);
    }

    [Test]
    public void MutatingAndQueryingPreparedTagSetDoesNotAllocate()
    {
        var registry = TagSystemFixtureFactory.CreateSmallGameplayRegistry();
        var set = registry.CreateTagSet(TagSystemFixtureFactory.EffectClassification);
        var dot = registry.GetTagId("Effect.Damage.Poison.Dot");
        var damage = registry.GetTagId("Effect.Damage");
        var query = registry.GetQuery(registry.GetQueryId("query.effect.cleanse_poison_removal"));

        bool Cycle()
        {
            set.Add(dot);
            var matched = set.HasDirect(dot) && set.HasExpanded(damage) && set.Matches(query);
            set.Remove(dot);
            set.Clear();
            return matched;
        }

        Assert.That(Cycle(), Is.True);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var valid = true;
        for (var i = 0; i < 100; i++) valid &= Cycle();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(valid, Is.True);
        Assert.That(allocated, Is.Zero);
    }
}
