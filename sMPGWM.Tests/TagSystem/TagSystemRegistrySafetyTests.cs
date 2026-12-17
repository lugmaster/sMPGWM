using sMPGWM.Scripts.TagSystem;
using sMPGWM.Scripts.TagSystem.Exceptions;

namespace sMPGWM.Tests.TagSystem;

[TestFixture]
public class TagSystemRegistrySafetyTests
{
    [Test]
    public void RegistryHashIncludesEveryQueryClauseAcrossMaskWords()
    {
        static TagRegistry Build(int all, int any, int none)
        {
            var builder = CreateBuilder(70);
            builder.RegisterQuery("query.test", "Conditions",
                all: [$"Condition.Tag{all:D3}"], any: [$"Condition.Tag{any:D3}"], none: [$"Condition.Tag{none:D3}"]);
            return builder.CompileAndFreeze();
        }

        var hash = Build(0, 1, 65).RegistryHash;
        Assert.That(Build(2, 1, 65).RegistryHash, Is.Not.EqualTo(hash));
        Assert.That(Build(0, 3, 65).RegistryHash, Is.Not.EqualTo(hash));
        Assert.That(Build(0, 1, 66).RegistryHash, Is.Not.EqualTo(hash));
    }

    [Test]
    public void RegistryHash_AndIdsIgnoreRegistrationOrder()
    {
        TagRegistry Build(bool reverse)
        {
            var builder = new TagRegistryBuilder();
            string[] domains = reverse ? ["Effects", "Conditions"] : ["Conditions", "Effects"];
            foreach (var domain in domains)
            {
                var root = domain == "Conditions" ? "Condition" : "Effect";
                builder.RegisterDomain(domain, root, "Test domain.");
                string[] leaves = reverse ? ["B", "A"] : ["A", "B"];
                foreach (var leaf in leaves)
                {
                    builder.RegisterTag(domain, $"{root}.{leaf}");
                    builder.RegisterQuery($"query.{root}.{leaf}", domain, all: [$"{root}.{leaf}"]);
                }
            }

            return builder.CompileAndFreeze();
        }

        var first = Build(false);
        var second = Build(true);
        Assert.That(second.RegistryHash, Is.EqualTo(first.RegistryHash));
        Assert.That(second.Domains.Select(d => (d.Id, d.DomainKey)),
            Is.EqualTo(first.Domains.Select(d => (d.Id, d.DomainKey))));
        Assert.That(second.Tags.Select(t => (t.Id, t.CanonicalName, t.DomainId, t.DomainLocalIndex)),
            Is.EqualTo(first.Tags.Select(t => (t.Id, t.CanonicalName, t.DomainId, t.DomainLocalIndex))));
        Assert.That(second.Queries.Select(q => (q.Id, q.QueryKey)),
            Is.EqualTo(first.Queries.Select(q => (q.Id, q.QueryKey))));
    }

    [Test]
    public void QueryRejectsForeignRegistriesEvenWithMatchingHashes()
    {
        static TagRegistry Compile(int count) => CreateBuilder(count)
            .RegisterQuery("query.test", "Conditions", all: ["Condition.Tag000"])
            .CompileAndFreeze();

        var local = Compile(2);
        var set = local.CreateTagSet("Conditions");
        set.Add(local.GetTagId("Condition.Tag000"));
        var identical = Compile(2);
        Assert.That(identical.RegistryHash, Is.EqualTo(local.RegistryHash));
        foreach (var foreign in new[] { identical, Compile(70) })
        {
            var query = foreign.GetQuery(foreign.GetQueryId("query.test"));
            Assert.That(query.DomainId, Is.EqualTo(set.DomainId));
            Assert.Throws<TagException>(() => set.Matches(query));
            Assert.That(set.TryMatches(query, out var matches), Is.False);
            Assert.That(matches, Is.False);
        }
        var localQueryId = local.GetQueryId("query.test");
        Assert.That(set.Matches(localQueryId), Is.True);
        Assert.That(set.Matches(local.GetQuery(localQueryId)), Is.True);
        Assert.That(set.TryMatches(local.GetQuery(localQueryId), out var localMatch), Is.True);
        Assert.That(localMatch, Is.True);
    }

    [Test]
    public void Registry_CollectionsCannotMutateCompiledTables()
    {
        var registry = CreateBuilder(2)
            .RegisterQuery("query.test", "Conditions", all: ["Condition.Tag000"])
            .CompileAndFreeze();
        var originalHash = registry.RegistryHash;
        var domains = registry.Domains;
        var tags = registry.Tags;
        var queries = registry.Queries;
        AssertReadOnly(registry.Domains);
        AssertReadOnly(registry.Tags);
        AssertReadOnly(registry.Queries);
        Assert.That(registry.GetDomain(registry.Domains[0].Id), Is.SameAs(registry.Domains[0]));
        Assert.That(registry.GetTag(registry.Tags[0].Id), Is.SameAs(registry.Tags[0]));
        Assert.That(registry.GetQuery(registry.Queries[0].Id), Is.SameAs(registry.Queries[0]));
        Assert.That(registry.RegistryHash, Is.EqualTo(originalHash));
        Assert.That(registry.Domains, Is.SameAs(domains));
        Assert.That(registry.Tags, Is.SameAs(tags));
        Assert.That(registry.Queries, Is.SameAs(queries));
    }

    private static void AssertReadOnly<T>(IReadOnlyList<T> items)
    {
        var original = items.ToArray();
        Assert.That(items, Is.Not.InstanceOf<T[]>());
        var list = (IList<T>)items;
        Assert.That(list.IsReadOnly, Is.True);
        Assert.Throws<NotSupportedException>(() => list[0] = default!);
        Assert.Throws<NotSupportedException>(() => list.Clear());
        Assert.That(items, Is.EqualTo(original));
    }

    private static TagRegistryBuilder CreateBuilder(int tagCount)
    {
        var builder = new TagRegistryBuilder()
            .RegisterDomain("Conditions", "Condition", "Test conditions.");
        for (var i = 0; i < tagCount; i++)
        {
            builder.RegisterTag("Conditions", $"Condition.Tag{i:D3}");
        }

        return builder;
    }
}
