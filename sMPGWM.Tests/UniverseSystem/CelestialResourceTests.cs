using Godot;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.UniverseSystem;

public sealed class CelestialResourceTests
{
    private static readonly UniverseCelestialDefinition[] Definitions = [Definition("ice_celestial"), Definition("dark_celestial")];
    private static readonly Dictionary<string, string> Resources = new() { ["iron_ore"] = "Iron Ore", ["lithium_ore"] = "Lithium Ore" };

    [Test]
    public void DefinitionIdentityAttachesTheSameImmutableResourcesAcrossRuntimeVariants()
    {
        var resources = Parse("- celestial_id: ice_celestial\n  resources: [lithium_ore, iron_ore]");
        var first = Body(0, 0);
        var variant = first with { Id = 1, SurfaceSeed = 42, FrameIndex = 5, Position = new Vector2(30, 40) };
        var manifest = Manifest([first, variant], resources);
        var a = new CelestialRuntime(first, manifest);
        var b = new CelestialRuntime(variant, manifest);
        Assert.Multiple(() =>
        {
            Assert.That(a.CelestialId, Is.EqualTo("ice_celestial"));
            Assert.That(a.Resources, Is.EqualTo(new[] { "iron_ore", "lithium_ore" }));
            Assert.That(b.Resources, Is.SameAs(a.Resources));
            Assert.That(a.Id, Is.Not.EqualTo(b.Id));
            Assert.That(a.Radius, Is.EqualTo(1000).Within(.001));
            Assert.That(a.Residency, Is.EqualTo(CelestialResidency.Unloaded));
        });
        Assert.Throws<NotSupportedException>(() => ((IList<string>)a.Resources)[0] = "changed");
    }

    [Test]
    public void MissingAndEmptyEntriesMeanNoResourcesAndHaveEquivalentContentIdentity()
    {
        var empty = Parse("- celestial_id: ice_celestial\n  resources: []");
        Assert.That(empty.GetResources("ice_celestial"), Is.Empty);
        Assert.That(empty.GetResources("dark_celestial"), Is.Empty);
        Assert.That(empty.Identity, Is.EqualTo(CelestialResourceCatalogue.Empty.Identity));
    }

    [TestCase("- celestial_id: unknown\n  resources: []")]
    [TestCase("- celestial_id: ice_celestial\n  resources: [unknown]")]
    [TestCase("- celestial_id: ice_celestial\n  resources: [iron_ore, iron_ore]")]
    [TestCase("- celestial_id: ice_celestial\n  resources: []\n- celestial_id: ice_celestial\n  resources: []")]
    [TestCase("- celestial_id: ice_celestial\n  resources: null")]
    [TestCase("- celestial_id: ice_celestial\n  resources: []\n  quantity: 2")]
    public void InvalidMappingsFailAtLoad(string entries) => Assert.Throws<ArgumentException>(() => Parse(entries));

    [Test]
    public void ReorderingListsDoesNotChangeIdentityButChangingResourceMembershipDoes()
    {
        var first = Parse("- celestial_id: ice_celestial\n  resources: [iron_ore, lithium_ore]");
        var reordered = Parse("- celestial_id: ice_celestial\n  resources: [lithium_ore, iron_ore]");
        var changed = Parse("- celestial_id: ice_celestial\n  resources: [iron_ore]");
        Assert.That(reordered.Identity, Is.EqualTo(first.Identity));
        Assert.That(changed.Identity, Is.Not.EqualTo(first.Identity));
    }

    [Test]
    public void TooltipsResolveResourceDisplayNamesWithoutTextureOrResidency()
    {
        var first = Body(0, 0);
        var empty = Body(1, 1);
        var manifest = Manifest([first, empty], Parse("- celestial_id: ice_celestial\n  resources: [iron_ore, lithium_ore]"));
        Assert.That(CelestialTooltip.Format(first, manifest), Does.Contain("Resources: Iron Ore, Lithium Ore"));
        Assert.That(CelestialTooltip.Format(empty, manifest), Does.Contain("Resources: None"));
    }

    [Test]
    public void BundledMappingsCoverEveryDefinitionWithOneToFiveExistingResourcesAndValidateSchema()
    {
        var root = RepositoryRoot();
        var universeText = File.ReadAllText(Path.Combine(root, "world/universe.yml"));
        var celestialText = File.ReadAllText(Path.Combine(root, "world/celestial_definitions.yml"));
        var preset = UniverseSizeCatalog.Parse(universeText, celestialText, "small");
        var resourceText = File.ReadAllText(Path.Combine(root, "worlds/celestial_resources.yml"));
        var schema = File.ReadAllText(Path.Combine(root, "worlds/celestial_resources.schema.yml"));
        Assert.That(YamlParser.ValidateAndReturn(resourceText, schema, "resources", "schema").IsSuccess, Is.True);
        var items = (Newtonsoft.Json.Linq.JObject)YamlParser.ParseToken(File.ReadAllText(Path.Combine(root, "items/resources.yml")), "items").Value!;
        var names = new Dictionary<string, string>();
        foreach (var item in items["Items"]!) names.Add((string)item["Id"]!, (string)item["DisplayName"]!);
        var catalogue = CelestialResourceCatalogue.Parse(resourceText, preset.Celestials, names);
        foreach (var definition in preset.Celestials)
            Assert.That(catalogue.GetResources(definition.Id).Count, Is.InRange(1, 5), definition.Id);
    }

    private static CelestialResourceCatalogue Parse(string entries) =>
        CelestialResourceCatalogue.Parse("version: 1\ncelestials:\n" + entries, Definitions, Resources);

    private static UniverseManifest Manifest(UniverseBody[] bodies, CelestialResourceCatalogue resources) =>
        new(1, "test", new Vector2(10000, 10000), Vector2.Zero, 0, bodies, [], Definitions)
        { ParallaxFactor = .6f, Resources = resources };

    private static UniverseBody Body(int id, int definition) =>
        new(id, -1, 0, UniverseBodyRole.Planet, Vector2.Zero, 600, definition, 1, 0, 0, Vector2.One * .5f, false);

    private static UniverseCelestialDefinition Definition(string id) =>
        new(id, "ice", "", false, 4096, new(), [], [], [], [], 1) { Name = id };

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory != null)
        {
            var candidate = Path.Combine(directory.FullName, "sMPGWM.Game/assets/game_data");
            if (Directory.Exists(candidate)) return candidate;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException();
    }
}
