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
        Assert.That(GameConfig.ParseUniverseSize(size), Is.EqualTo(size));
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

    [TestCase("Small")]
    [TestCase(" medium ")]
    public void UnsupportedStartupSizesFailValidation(string size)
    {
        Assert.Throws<InvalidOperationException>(() => GameConfig.ParseUniverseSize(size));
        Assert.Throws<ArgumentException>(() => Read(size));
    }

    [Test]
    public void UniverseRequiresKnownProfilesAndValidPlanetSizes()
    {
        var document = (JObject)YamlParser.ParseToken(ReadFile("universe.yml"), "universe").Value!;
        var profiles = (JObject)document["Sizes"]!;
        var celestials = ReadFile("celestial_definitions.yml");
        profiles["medium"]!["AllowedPlanetSizes"] = new JArray("ultra_large");
        Assert.Throws<ArgumentException>(() => UniverseSizeCatalog.Parse(document.ToString(), celestials, "medium"), "Invalid planet size");
        profiles.Remove("medium");
        Assert.Throws<ArgumentException>(() => UniverseSizeCatalog.Parse(document.ToString(), celestials, "small"), "Missing medium profile");
    }

    [Test]
    public void CelestialsRequireCurrentVersionAndNonemptyDefinitions()
    {
        var document = (JObject)YamlParser.ParseToken(ReadFile("celestial_definitions.yml"), "celestials").Value!;
        var universe = ReadFile("universe.yml");
        var version = document["Version"]!;
        document["Version"] = 6;
        Assert.Throws<ArgumentException>(() => UniverseSizeCatalog.Parse(universe, document.ToString(), "small"), "Numeric version");
        document["Version"] = "5.0";
        Assert.Throws<ArgumentException>(() => UniverseSizeCatalog.Parse(universe, document.ToString(), "small"), "Wrong major version");
        document["Version"] = version;
        document["Celestials"] = new JArray();
        Assert.Throws<ArgumentException>(() => UniverseSizeCatalog.Parse(universe, document.ToString(), "small"), "Empty catalogue");
    }

    [Test]
    public void DesignerVersionsChangeCompatibilityWithoutChangingGeneratedWorld()
    {
        var universe = ReadFile("universe.yml");
        var document = (JObject)YamlParser.ParseToken(ReadFile("celestial_definitions.yml"), "celestials").Value!;
        document["Version"] = "6.0";
        var original = UniverseSizeCatalog.Parse(universe, document.ToString(), "small");
        document["Version"] = "6.99";
        var changed = UniverseSizeCatalog.Parse(universe, document.ToString(), "small");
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

    [Test]
    public void OnlySelectedProfileChangesAffectIdentityButAllAreValidated()
    {
        var parsed = YamlParser.ParseToken(ReadFile("universe.yml"), "universe-size-test");
        Assert.That(parsed.IsSuccess, Is.True);
        var document = (JObject)parsed.Value!;
        var original = Read("small");
        var large = Read("large");
        document["Sizes"]!["large"]!["Systems"]!["small"] = new JArray(13, 13);
        var selected = UniverseSizeCatalog.Parse(document.ToString(), ReadFile("celestial_definitions.yml"), "small");
        Assert.That(selected.Identity, Is.EqualTo(original.Identity));
        Assert.That(selected.LayoutSeed, Is.EqualTo(original.LayoutSeed));
        var changed = UniverseSizeCatalog.Parse(document.ToString(), ReadFile("celestial_definitions.yml"), "large");
        Assert.That(changed.Identity, Is.Not.EqualTo(large.Identity));
        Assert.That(changed.LayoutSeed, Is.Not.EqualTo(large.LayoutSeed));
        document["Sizes"]!["large"]!["Systems"]!["small"] = new JArray(-1, -1);
        Assert.Throws<ArgumentException>(() => UniverseSizeCatalog.Parse(document.ToString(), ReadFile("celestial_definitions.yml"), "small"));
    }

    private static UniversePreset Read(string size)
        => UniverseSizeCatalog.Parse(ReadFile("universe.yml"), ReadFile("celestial_definitions.yml"), size);

    private static string ReadFile(string name)
    {
        var repository = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../.."));
        return File.ReadAllText(Path.Combine(repository, "sMPGWM.Game/assets/game_data/entities/worlds", name));
    }
}
