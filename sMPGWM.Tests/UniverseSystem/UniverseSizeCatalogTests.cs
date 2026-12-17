using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.UniverseSystem;

public sealed class UniverseSizeCatalogTests
{
    [TestCase("small", 4, 1, 0)]
    [TestCase("medium", 8, 2, 1)]
    [TestCase("large", 12, 3, 2)]
    public void ShippedProfilesGenerateTheAgreedSystemsAndMoonRanges(string size, int small, int medium, int large)
    {
        var preset = Read(size);
        Assert.That(preset.Systems, Is.EqualTo(new[] { new[] { small, small }, new[] { medium, medium }, new[] { large, large } }));
        Assert.That(preset.Planets, Is.EqualTo(new[] { 5, 7 }));
        Assert.That(preset.Sizes, Is.EqualTo(large == 0 ? new[] { 0, 1 } : new[] { 0, 1, 2 }));
        Assert.That(preset.Moons, Is.EqualTo(new[] { new[] { 1, 2 }, new[] { 2, 3 }, large == 0 ? new[] { 0, 0 } : new[] { 1, 3 } }));
        var manifest = UniverseGenerator.Generate(preset);
        var systemCounts = new int[3];
        var planetCounts = new int[manifest.Systems.Length];
        var moonCounts = new int[manifest.Bodies.Length];
        var requiredPlanets = new bool[manifest.Systems.Length];
        foreach (var body in manifest.Bodies)
        {
            if (body.Role == UniverseBodyRole.Sun)
            {
                var category = Array.IndexOf(new[] { 1448f, 1773.5f, 2048f }, body.Radius);
                Assert.That(category, Is.InRange(0, 2));
                Assert.That(manifest.Systems[body.SystemId].Size, Is.EqualTo((UniverseSystemSize)category));
                systemCounts[category]++;
            }
            else if (body.Role == UniverseBodyRole.Planet)
            {
                planetCounts[body.SystemId]++;
                if (preset.Celestials[body.CelestialIndex].GameType == preset.RequiredPlanetGameTypes[1]) requiredPlanets[body.SystemId] = true;
            }
            else moonCounts[body.ParentId]++;
        }
        Assert.That(systemCounts, Is.EqualTo(new[] { small, medium, large }));
        foreach (var count in planetCounts) Assert.That(count, Is.InRange(5, 7));
        foreach (var body in manifest.Bodies)
        {
            if (body.Role != UniverseBodyRole.Planet) continue;
            var category = Array.IndexOf(new[] { 1024f, 1211.5f, 1373.5f }, body.Radius);
            Assert.That(category, Is.InRange(0, 2));
            Assert.That(moonCounts[body.Id], Is.InRange(preset.Moons[category][0], preset.Moons[category][1]));
        }
        foreach (var system in manifest.Systems)
            if (manifest.Bodies[system.SunId].Radius == 1773.5f)
                Assert.That(requiredPlanets[system.Id], Is.True, "Every medium system retains its required planet.");
    }

    [Test]
    public void SmallProfileMatchesTheNamedCelestialCatalogueIdentity()
    {
        var preset = ReadIdentityBaseline();
        Assert.That(preset.Name, Is.EqualTo("small_1.1"));
        Assert.That(preset.Identity, Is.EqualTo("7c8e82858c35ecc192649b40847c3c7296b975ea18560cdf3ad3354a594815e0"));
    }

    [Test]
    public void EverySizeHasADistinctAndDeterministicManifest()
    {
        var identities = new HashSet<string>();
        foreach (var size in new[] { "small", "medium", "large" })
        {
            var first = UniverseGenerator.Generate(Read(size));
            var repeated = UniverseGenerator.Generate(Read(size));
            Assert.That(identities.Add(first.Identity), Is.True);
            Assert.That(repeated.Identity, Is.EqualTo(first.Identity));
            Assert.That(repeated.Seed, Is.EqualTo(first.Seed));
            Assert.That(repeated.Bounds, Is.EqualTo(first.Bounds));
            Assert.That(repeated.SpawnPosition, Is.EqualTo(first.SpawnPosition));
            Assert.That(repeated.Bodies, Is.EqualTo(first.Bodies));
            Assert.That(repeated.Systems, Is.EqualTo(first.Systems));
        }
    }

    [Test]
    [NonParallelizable]
    public void ParallaxDoesNotEnterAnySelectedProfileGeometryOrIdentity()
    {
        var property = typeof(GameConfig).GetProperty(nameof(GameConfig.CelestialParallaxFactor))!;
        var original = GameConfig.CelestialParallaxFactor;
        try
        {
            foreach (var size in new[] { "small", "medium", "large" })
            {
                property.SetValue(null, 0.6f);
                var reference = UniverseGenerator.Generate(Read(size));
                foreach (var factor in new[] { 0.01f, 0.4f, 1f })
                {
                    property.SetValue(null, factor);
                    var actual = UniverseGenerator.Generate(Read(size));
                    Assert.That(actual.Identity, Is.EqualTo(reference.Identity));
                    Assert.That(actual.Bounds, Is.EqualTo(reference.Bounds));
                    Assert.That(actual.SpawnPosition, Is.EqualTo(reference.SpawnPosition));
                    Assert.That(actual.Bodies, Is.EqualTo(reference.Bodies));
                    Assert.That(actual.Systems, Is.EqualTo(reference.Systems));
                }
            }
        }
        finally { property.SetValue(null, original); }
    }

    [TestCase("small")]
    [TestCase("medium")]
    [TestCase("large")]
    public void ConfigAcceptsSupportedStartupSizes(string size)
        => Assert.That(GameConfig.ParseUniverseSize(size), Is.EqualTo(size));

    [TestCase("")]
    [TestCase("Small")]
    [TestCase("huge")]
    [TestCase(" medium ")]
    public void UnsupportedStartupSizesFailValidation(string size)
    {
        Assert.Throws<InvalidOperationException>(() => GameConfig.ParseUniverseSize(size));
        Assert.Throws<ArgumentException>(() => Read(size));
    }

    [TestCase("Version")]
    [TestCase("missing-profile")]
    [TestCase("unknown-root-key")]
    [TestCase("unknown-profile-key")]
    [TestCase("invalid-count")]
    [TestCase("unsupported-planet-size")]
    public void InvalidUniverseDefinitionsAreRejected(string failure)
    {
        var text = ReadFile("universe.yml");
        var parsed = YamlParser.ParseToken(text, "universe-size-test");
        Assert.That(parsed.IsSuccess, Is.True);
        var document = (JObject)parsed.Value!;
        if (failure == "Version") document["Version"] = 999;
        else if (failure == "missing-profile") ((JObject)document["Sizes"]!).Remove("medium");
        else if (failure == "unknown-root-key") document["unexpected"] = true;
        else if (failure == "unknown-profile-key") document["Sizes"]!["medium"]!["unexpected"] = true;
        else if (failure == "invalid-count") document["Sizes"]!["medium"]!["Systems"]!["small"] = new JArray(-1, -1);
        else document["Sizes"]!["medium"]!["AllowedPlanetSizes"] = new JArray("ultra_large");
        Assert.Throws<ArgumentException>(() => UniverseSizeCatalog.Parse(document.ToString(), ReadFile("celestial_definitions.yml"), "medium"));
    }

    [TestCase("0")]
    [TestCase("-1")]
    [TestCase("true")]
    [TestCase("null")]
    [TestCase("\"invalid\"")]
    [TestCase("\"3.8\"")]
    [TestCase("NaN")]
    [TestCase("Infinity")]
    [TestCase("1e309")]
    public void CelestialVersionsMustBeVersionStrings(string version)
    {
        var text = ReadCelestialsWithVersion(version);
        Assert.Throws<ArgumentException>(() => UniverseSizeCatalog.Parse(ReadFile("universe.yml"), text, "small"));
    }

    [TestCase("\"4.1\"")]
    [TestCase("\"4.8\"")]
    [TestCase("\"4.99\"")]
    public void DesignerVersionsChangeCompatibilityWithoutChangingGeneratedWorld(string version)
    {
        var original = ReadIdentityBaseline();
        var text = ReadCelestialsWithVersion(version);
        var changed = UniverseSizeCatalog.Parse(ReadFile("universe.yml"), text, "small");
        var first = UniverseGenerator.Generate(original);
        var second = UniverseGenerator.Generate(changed);
        Assert.Multiple(() =>
        {
            Assert.That(changed.Identity, Is.Not.EqualTo(original.Identity));
            Assert.That(changed.LayoutSeed, Is.EqualTo(original.LayoutSeed));
            Assert.That(second.Identity, Is.Not.EqualTo(first.Identity));
            Assert.That(second.Bodies, Is.EqualTo(first.Bodies));
            Assert.That(second.Systems, Is.EqualTo(first.Systems));
            Assert.That(second.Bounds, Is.EqualTo(first.Bounds));
            Assert.That(second.SpawnBodyId, Is.EqualTo(first.SpawnBodyId));
            Assert.That(second.SpawnPosition, Is.EqualTo(first.SpawnPosition));
        });
    }

    [TestCase("obsolete-root")]
    [TestCase("missing-version")]
    [TestCase("extra-field")]
    [TestCase("empty-celestials")]
    public void CelestialCataloguesRequireTheCurrentFields(string failure)
    {
        var parsed = YamlParser.ParseToken(ReadFile("celestial_definitions.yml"), "celestial-catalog-test");
        Assert.That(parsed.IsSuccess, Is.True);
        var document = (JObject)parsed.Value!;
        if (failure == "obsolete-root")
        {
            document["Celestials"] = document["Celestials"];
            document.Remove("Celestials");
        }
        else if (failure == "missing-version") document.Remove("Version");
        else if (failure == "extra-field") document["Name"] = "Editor catalogue";
        else document["Celestials"] = new JArray();
        Assert.Throws<ArgumentException>(() => UniverseSizeCatalog.Parse(ReadFile("universe.yml"), document.ToString(), "small"));
    }

    [Test]
    public void UnselectedProfilesAreValidatedWithoutChangingTheSelectedIdentity()
    {
        var parsed = YamlParser.ParseToken(ReadFile("universe.yml"), "universe-size-test");
        Assert.That(parsed.IsSuccess, Is.True);
        var document = (JObject)parsed.Value!;
        var original = Read("small");
        document["Sizes"]!["large"]!["Systems"]!["small"] = new JArray(13, 13);
        var selected = UniverseSizeCatalog.Parse(document.ToString(), ReadFile("celestial_definitions.yml"), "small");
        Assert.That(selected.Identity, Is.EqualTo(original.Identity));
        Assert.That(selected.LayoutSeed, Is.EqualTo(original.LayoutSeed));
        document["Sizes"]!["large"]!["Systems"]!["small"] = new JArray(-1, -1);
        Assert.Throws<ArgumentException>(() => UniverseSizeCatalog.Parse(document.ToString(), ReadFile("celestial_definitions.yml"), "small"));
    }

    [Test]
    public void SelectedSizeChangesArePartOfTheCompatibilityIdentity()
    {
        var parsed = YamlParser.ParseToken(ReadFile("universe.yml"), "universe-size-test");
        Assert.That(parsed.IsSuccess, Is.True);
        var document = (JObject)parsed.Value!;
        document["Sizes"]!["medium"]!["Systems"]!["small"] = new JArray(9, 9);
        var changed = UniverseSizeCatalog.Parse(document.ToString(), ReadFile("celestial_definitions.yml"), "medium");
        Assert.That(changed.Identity, Is.Not.EqualTo(Read("medium").Identity));
        Assert.That(changed.LayoutSeed, Is.Not.EqualTo(Read("medium").LayoutSeed));
    }

    private static UniversePreset Read(string size)
        => UniverseSizeCatalog.Parse(ReadFile("universe.yml"), ReadFile("celestial_definitions.yml"), size);

    // Keep the reference hash stable when the designer exports a new catalogue version.
    private static UniversePreset ReadIdentityBaseline()
        => UniverseSizeCatalog.Parse(ReadFile("universe.yml"), ReadCelestialsWithVersion("\"4.0\""), "small");

    private static string ReadCelestialsWithVersion(string version)
    {
        var text = ReadFile("celestial_definitions.yml");
        Assert.That(text, Does.StartWith("Version:"));
        return "Version: " + version + text[text.IndexOf('\n')..];
    }

    private static string ReadFile(string name)
    {
        var repository = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../.."));
        return File.ReadAllText(Path.Combine(repository, "sMPGWM.Game/assets/game_data/entities/worlds", name));
    }
}
