using sMPGWM.Scripts.TagSystem;
using sMPGWM.Scripts.TagSystem.Exceptions;
using sMPGWM.Scripts.TagSystem.Ids;
using sMPGWM.Scripts.TagSystem.Queries;

namespace sMPGWM.Tests.TagSystem;

[TestFixture]
public class TagSystemStartupTests
{
    [Test]
    public void CompilationFreezesBuilderAndResolvesHierarchyByRoot()
    {
        var builder = TagSystemFixtureFactory.CreateSmallGameplayBuilder();
        var registry = builder.CompileAndFreeze();
        Assert.Throws<TagException>(() => builder.RegisterTag(TagSystemFixtureFactory.EntityCondition, "Condition.New"));

        var domain = registry.GetDomainId(TagSystemFixtureFactory.EffectClassification);
        Assert.That(registry.GetDomainIdByRootPrefix("Effect"), Is.EqualTo(domain));
        Assert.Throws<TagException>(() => registry.GetDomainIdByRootPrefix("Unknown"));
        var effect = registry.GetTag(registry.GetTagId("Effect"));
        var damage = registry.GetTag(registry.GetTagId("Effect.Damage"));
        Assert.That(effect.IsRoot, Is.True);
        Assert.That(effect.ParentId, Is.EqualTo(TagId.Invalid));
        Assert.That(damage.IsRoot, Is.False);
        Assert.That(damage.ParentId, Is.EqualTo(effect.Id));
        Assert.That(damage.IsAssignable, Is.False);

        var metadata = registry.GetDomain(domain);
        Assert.That(metadata.CanonicalTagCount, Is.EqualTo(metadata.AssignableTagCount + metadata.NonAssignableTagCount));
        Assert.That(metadata.DomainMaskWordCount, Is.EqualTo((metadata.CanonicalTagCount + 63) / 64));
        Assert.That(metadata.DomainMaskByteSize, Is.EqualTo(metadata.DomainMaskWordCount * sizeof(ulong)));
    }

    [Test]
    public void DuplicateDomainDiagnosticsIdentifyTheOffendingField()
    {
        var builder = TagSystemFixtureFactory.CreateDomainOnlyBuilder()
            .RegisterDomain(TagSystemFixtureFactory.EntityCondition, "Condition2", "Duplicate key.");

        var exception = Assert.Throws<TagValidationException>(() => builder.CompileAndFreeze());

        Assert.That(exception!.Message, Does.Contain("Gameplay tag validation failed"));
        Assert.That(exception.Message, Does.Contain("DuplicateDomainKey"));
        Assert.That(exception.Message, Does.Contain("Domains[8].DomainKey"));
        AssertValidationCode(TagSystemFixtureFactory.CreateDomainOnlyBuilder()
            .RegisterDomain("ConditionMirror", "Condition", "Duplicate root."), "DuplicateRootPrefix");
    }

    [Test]
    public void CanonicalTagsRequireKnownDomainsUniqueNamesAndEveryParent()
    {
        AssertValidationCode(TagSystemFixtureFactory.CreateDomainOnlyBuilder()
            .RegisterTag("MissingDomain", "Missing.Tag"), "UnknownDomain");
        AssertValidationCode(TagSystemFixtureFactory.CreateDomainOnlyBuilder()
            .RegisterTag(TagSystemFixtureFactory.EntityCondition, "Dead"), "ShortNamesDisabled");
        AssertValidationCode(TagSystemFixtureFactory.CreateDomainOnlyBuilder()
            .RegisterTag(TagSystemFixtureFactory.EntityCondition, "Condition.Dead")
            .RegisterTag(TagSystemFixtureFactory.EntityCondition, "Condition.Dead"), "DuplicateCanonicalName");
        var builder = TagSystemFixtureFactory.CreateDomainOnlyBuilder()
            .RegisterTag(TagSystemFixtureFactory.EffectClassification, "Effect.Damage.Poison.Dot");

        var exception = Assert.Throws<TagValidationException>(() => builder.CompileAndFreeze());

        Assert.That(exception!.Diagnostics, Has.Some.Matches<TagValidationDiagnostic>(d => d.Code == "MissingParentTag"));
        Assert.That(exception.Diagnostics, Has.Some.Matches<TagValidationDiagnostic>(d => d.InvalidValue == "Effect.Damage"));
        Assert.That(exception.Diagnostics, Has.Some.Matches<TagValidationDiagnostic>(d => d.InvalidValue == "Effect.Damage.Poison"));
    }

    [TestCase("All")]
    [TestCase("Any")]
    [TestCase("None")]
    public void Query_RejectsUnknownCanonicalSelectors(string clause)
    {
        var builder = TagSystemFixtureFactory.CreateSmallGameplayBuilder();
        string[] selectors = ["Condition.Unknown"];
        builder.RegisterQuery("query.unknown", TagSystemFixtureFactory.EntityCondition,
            all: clause == "All" ? selectors : null,
            any: clause == "Any" ? selectors : null,
            none: clause == "None" ? selectors : null,
            matchAll: true);

        var exception = Assert.Throws<TagValidationException>(() => builder.CompileAndFreeze());

        Assert.That(exception!.Diagnostics, Has.Some.Matches<TagValidationDiagnostic>(diagnostic =>
            diagnostic.Code == "UnknownTag" &&
            diagnostic.FieldPath.EndsWith($".{clause}[0]", StringComparison.Ordinal) &&
            diagnostic.InvalidValue == "Condition.Unknown"));
    }

    [TestCase(-1)]
    [TestCase(2)]
    public void Query_RejectsInvalidMatchMode(int matchMode)
    {
        var builder = new TagRegistryBuilder()
            .RegisterDomain("Conditions", "Condition", "Test conditions.")
            .RegisterQuery("query.invalid", "Conditions", matchMode: (TagQueryMatchMode)matchMode, matchAll: true);

        var exception = Assert.Throws<TagValidationException>(() => builder.CompileAndFreeze());

        Assert.That(exception!.Diagnostics, Has.Some.Matches<TagValidationDiagnostic>(diagnostic =>
            diagnostic.Code == "InvalidMatchMode" &&
            diagnostic.FieldPath == "Queries[0].MatchMode"));
    }

    [Test]
    public void Registry_MissingNamesFailStrictAndTryLookups()
    {
        var registry = TagSystemFixtureFactory.CreateSmallGameplayRegistry();

        Assert.Throws<TagException>(() => registry.GetDomainId("Unknown"));
        Assert.That(registry.TryGetDomainId("Unknown", out var domainId), Is.False);
        Assert.That(domainId, Is.EqualTo(TagDomainId.Invalid));
        Assert.Throws<TagException>(() => registry.GetTagId("Condition.Unknown"));
        Assert.That(registry.TryGetTagId("Condition.Unknown", out var tagId), Is.False);
        Assert.That(tagId, Is.EqualTo(TagId.Invalid));
        Assert.Throws<TagException>(() => registry.GetQueryId("query.unknown"));
        Assert.That(registry.TryGetQueryId("query.unknown", out var queryId), Is.False);
        Assert.That(queryId, Is.EqualTo(TagQueryId.Invalid));
    }

    [TestCase(0UL)]
    [TestCase(65535UL)]
    [TestCase(65536UL)]
    [TestCase(ulong.MaxValue)]
    public void Registry_InvalidIdsFailThroughPublicOperations(ulong value)
    {
        var registry = TagSystemFixtureFactory.CreateSmallGameplayRegistry();
        var set = registry.CreateTagSet(TagSystemFixtureFactory.EntityCondition);
        var domainId = new TagDomainId(value);
        var tagId = new TagId(value);
        var queryId = new TagQueryId(value);

        Assert.Throws<TagException>(() => registry.GetDomain(domainId));
        Assert.Throws<TagException>(() => registry.CreateTagSet(domainId));
        Assert.Throws<TagException>(() => registry.GetTag(tagId));
        Assert.Throws<TagException>(() => registry.GetQuery(queryId));
        Assert.Throws<TagException>(() => set.Add(tagId));
        Assert.Throws<TagException>(() => set.Remove(tagId));
        Assert.Throws<TagException>(() => set.HasDirect(tagId));
        Assert.Throws<TagException>(() => set.HasExpanded(tagId));
        Assert.That(set.TryAdd(tagId), Is.False);
        Assert.That(set.TryRemove(tagId), Is.False);
        Assert.That(set.TryHasDirect(tagId, out var hasDirect), Is.False);
        Assert.That(hasDirect, Is.False);
        Assert.That(set.TryHasExpanded(tagId, out var hasExpanded), Is.False);
        Assert.That(hasExpanded, Is.False);
        Assert.Throws<TagException>(() => set.Matches(queryId));
        Assert.That(set.TryMatches(queryId, out var matches), Is.False);
        Assert.That(matches, Is.False);
    }

    [Test]
    public void ExclusionOnlyQueryRequiresExplicitMatchAll()
    {
        AssertValidationCode(TagSystemFixtureFactory.CreateSmallGameplayBuilder()
            .RegisterQuery("query.effect.none", TagSystemFixtureFactory.EffectClassification,
                none: ["Effect.Immunity.Poison"]), "EmptyQueryRequiresMatchAll");
    }

    private static void AssertValidationCode(TagRegistryBuilder builder, string expectedCode)
    {
        var exception = Assert.Throws<TagValidationException>(() => builder.CompileAndFreeze());
        Assert.That(exception!.Diagnostics, Has.Some.Matches<TagValidationDiagnostic>(d => d.Code == expectedCode), expectedCode);
    }
}
