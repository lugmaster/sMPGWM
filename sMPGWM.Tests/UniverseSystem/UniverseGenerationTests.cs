using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.ParallaxSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.UniverseSystem;

public sealed class UniverseGenerationTests
{
    private static readonly string[] SizeNames = ["small", "medium", "large"];
    private static readonly int[] PlanetDiameters = [2048, 2423, 2747];

    [Test]
    public void StandardPresetMatchesEveryBodyInThePinnedAuthoringOutput()
    {
        var manifest = Generate();
        var fixture = JObject.Parse(File.ReadAllText(RepositoryFile("sMPGWM.Tests/UniverseSystem/Fixtures/uv4_small1.json")));
        var expected = (JArray)fixture["bodies"]!;
        Assert.That(manifest.Bodies, Has.Length.EqualTo(expected.Count));
        Assert.That(manifest.Bounds.X, Is.EqualTo((double)fixture["bounds"]![0]!).Within(0.03));
        Assert.That(manifest.Bounds.Y, Is.EqualTo((double)fixture["bounds"]![1]!).Within(0.03));
        for (var i = 0; i < manifest.Bodies.Length; i++)
        {
            var body = manifest.Bodies[i];
            var row = expected[i];
            Assert.Multiple(() =>
            {
                Assert.That(body.Id, Is.EqualTo((int)row["id"]!), $"body {i} identity");
                Assert.That(body.ParentId, Is.EqualTo((int)row["parent"]!), $"body {i} parent");
                Assert.That(body.SystemId, Is.EqualTo((int)row["system"]!), $"body {i} system");
                Assert.That(body.Role.ToString().ToLowerInvariant() + "s", Is.EqualTo((string)row["role"]!), $"body {i} role");
                Assert.That(body.Position.X, Is.EqualTo((double)row["x"]!).Within(0.03), $"body {i} x");
                Assert.That(body.Position.Y, Is.EqualTo((double)row["y"]!).Within(0.03), $"body {i} y");
                Assert.That(body.Radius, Is.EqualTo((double)row["radius"]!).Within(0.001), $"body {i} radius");
                Assert.That(manifest.Orbs[body.OrbIndex].Id, Is.EqualTo((string)row["preset"]!), $"body {i} preset");
                Assert.That(body.SurfaceSeed, Is.EqualTo((int)row["surface_seed"]!), $"body {i} surface seed");
                Assert.That(body.FrameIndex, Is.EqualTo((int)row["frame_index"]!), $"body {i} variant");
                Assert.That(body.Rotation, Is.EqualTo((double)row["rotation"]!).Within(1e-6), $"body {i} rotation");
                Assert.That(body.LightOrigin.X, Is.EqualTo((double)row["light_origin"]![0]!).Within(1e-6), $"body {i} lighting x");
                Assert.That(body.LightOrigin.Y, Is.EqualTo((double)row["light_origin"]![1]!).Within(1e-6), $"body {i} lighting y");
            });
        }
    }

    [Test]
    public void ScaleAndSpawnSelectionDoNotDependOnChunks()
    {
        var manifest = Generate();
        var largestSun = 0f;
        var corner = new Vector2(0, manifest.Bounds.Y);
        var nearest = -1;
        var distance = double.PositiveInfinity;
        foreach (var body in manifest.Bodies)
        {
            if (body.Role == UniverseBodyRole.Sun) largestSun = Math.Max(largestSun, 2 * body.CoreRadius);
            if (body.Role != UniverseBodyRole.Planet) continue;
            var dx = (double)body.Position.X - corner.X;
            var dy = (double)body.Position.Y - corner.Y;
            if (dx * dx + dy * dy < distance) { nearest = body.Id; distance = dx * dx + dy * dy; }
        }
        Assert.That(largestSun, Is.EqualTo(3547));
        Assert.That(manifest.SpawnBodyId, Is.EqualTo(nearest));
        Assert.That(manifest.SpawnPosition, Is.EqualTo(manifest.Bodies[nearest].Position));
        for (var a = 0; a < manifest.Systems.Length; a++)
            for (var b = 0; b < a; b++)
                Assert.That(manifest.Systems[a].Position.DistanceTo(manifest.Systems[b].Position),
                    Is.GreaterThan(manifest.Systems[a].Radius + manifest.Systems[b].Radius));
        foreach (var body in manifest.Bodies)
        {
            Assert.That(body.Position.X - body.Radius, Is.GreaterThanOrEqualTo(0));
            Assert.That(body.Position.Y - body.Radius, Is.GreaterThanOrEqualTo(0));
            Assert.That(body.Position.X + body.Radius, Is.LessThanOrEqualTo(manifest.Bounds.X));
            Assert.That(body.Position.Y + body.Radius, Is.LessThanOrEqualTo(manifest.Bounds.Y));
        }
    }

    [Test]
    public void RepeatedGenerationReproducesTheManifestWithoutSceneNodes()
    {
        var first = Generate();
        var second = Generate();
        Assert.That(first.Identity, Is.EqualTo(second.Identity));
        Assert.That(first.Bodies, Is.EqualTo(second.Bodies));
        Assert.That(first.Systems, Is.EqualTo(second.Systems));
        Assert.That(first.Bodies, Is.Not.Empty);
    }

    [TestCase(0, 2896, 2048, 558)]
    [TestCase(1, 3547, 2423, 661)]
    [TestCase(2, 4096, 2747, 749)]
    public void EverySizeHasSunLargerThanPlanetAndParentScaledMoons(int size, int sunDiameter, int planetDiameter,
        int moonDiameter)
    {
        var preset = SelectedPreset(size, 3, 3, size);
        foreach (var orb in preset.Orbs)
            if (Array.IndexOf(orb.Roles, UniverseBodyRole.Moon) >= 0) Array.Fill(orb.Sizes, size);

        var manifest = UniverseGenerator.Generate(preset);
        var moonCount = 0;
        foreach (var body in manifest.Bodies)
        {
            if (body.Role == UniverseBodyRole.Sun)
            {
                Assert.That(body.CoreRadius * 2, Is.EqualTo(sunDiameter));
                Assert.That(body.CoreRadius * 2, Is.GreaterThan(2747), "Every sun must exceed the largest planet.");
                continue;
            }
            var parent = manifest.Bodies[body.ParentId];
            Assert.That(parent.CoreRadius, Is.GreaterThan(body.CoreRadius), $"body {body.Id} must be smaller than its parent");
            if (body.Role == UniverseBodyRole.Planet)
            {
                Assert.That(body.CoreRadius * 2, Is.EqualTo(planetDiameter));
                continue;
            }
            moonCount++;
            Assert.That(parent.Role, Is.EqualTo(UniverseBodyRole.Planet));
            Assert.That(body.CoreRadius * 2, Is.EqualTo(moonDiameter));
            Assert.That(body.CoreRadius * 2, Is.EqualTo(Math.Round(parent.CoreRadius * 2 * 1737.4 / 6371)));
            Assert.That(body.Radius, Is.EqualTo(body.CoreRadius));
            Assert.That(manifest.Orbs[body.OrbIndex].Sizes, Does.Contain(size));
        }
        Assert.That(moonCount, Is.EqualTo(9));
    }

    [Test]
    public void DefaultPresetBodiesDoNotOverlapAtDefaultCelestialParallax()
    {
        var manifest = Generate();
        var factor = SpaceLayerOrder.Default.CelestialParallaxFactor;
        for (var i = 0; i < manifest.Bodies.Length; i++)
        {
            var first = manifest.Bodies[i];
            for (var j = 0; j < i; j++)
            {
                var second = manifest.Bodies[j];
                if (first.SystemId != second.SystemId) continue;
                Assert.That(first.Position.DistanceTo(second.Position) * factor,
                    Is.GreaterThan(first.CoreRadius + second.CoreRadius), $"bodies {first.Id} and {second.Id} overlap");
            }
        }
    }

    [TestCase(0, 1)]
    [TestCase(0, 3)]
    [TestCase(0, 4)]
    [TestCase(0, 5)]
    [TestCase(0, 6)]
    [TestCase(0, 7)]
    [TestCase(0, 10)]
    [TestCase(0, 30)]
    [TestCase(1, 1)]
    [TestCase(1, 3)]
    [TestCase(1, 4)]
    [TestCase(1, 5)]
    [TestCase(1, 6)]
    [TestCase(1, 7)]
    [TestCase(1, 10)]
    [TestCase(1, 30)]
    public void LargerPlanetsUseAtMostOneTierAndThirtyPercentOfEachSystem(int sunSize, int count)
    {
        var manifest = UniverseGenerator.Generate(SelectedPreset(sunSize, count, 0, 0, 1, 2));
        var larger = 0;
        var planets = 0;
        foreach (var body in manifest.Bodies)
        {
            if (body.Role != UniverseBodyRole.Planet) continue;
            planets++;
            var size = Array.IndexOf(PlanetDiameters, (int)(body.CoreRadius * 2));
            Assert.That(size, Is.InRange(0, sunSize + 1));
            Assert.That(body.CoreRadius, Is.LessThan(manifest.Bodies[body.ParentId].CoreRadius));
            if (size > sunSize) larger++;
        }
        Assert.That(planets, Is.EqualTo(count));
        Assert.That(larger, Is.EqualTo(count * 3 / 10));
    }

    [TestCase(0, 0)]
    [TestCase(0, 1)]
    [TestCase(0, 3)]
    [TestCase(0, 10)]
    [TestCase(1, 0)]
    [TestCase(1, 1)]
    [TestCase(1, 3)]
    [TestCase(1, 10)]
    [TestCase(2, 0)]
    [TestCase(2, 1)]
    [TestCase(2, 3)]
    [TestCase(2, 10)]
    public void OrbitalEnvelopesStayClearEvenWhenBodiesAlign(int sunSize, int moonCount)
    {
        var manifest = UniverseGenerator.Generate(SelectedPreset(sunSize, 7, moonCount, 0, 1, 2));
        Assert.That(MinimumOrbitalClearance(manifest), Is.GreaterThan(0.9));
    }

    [Test]
    public void LargestSupportedDenseLayoutRetainsSubpixelCoordinatePrecision()
    {
        var preset = SelectedPreset(2, 30, 10, 0, 1, 2);
        Array.Fill(preset.Systems[2], 12);
        var manifest = UniverseGenerator.Generate(preset);
        Assert.That(manifest.Bodies, Has.Length.EqualTo(3972));
        var maximumProjectedStep = 0d;
        foreach (var body in manifest.Bodies)
        {
            Assert.That(body.Position.IsFinite(), Is.True);
            maximumProjectedStep = Math.Max(maximumProjectedStep,
                Math.Max(MathF.BitIncrement(body.Position.X) - body.Position.X,
                    MathF.BitIncrement(body.Position.Y) - body.Position.Y) * 0.3);
        }
        Assert.That(maximumProjectedStep, Is.LessThan(1), "World-coordinate quantization must stay below one projected pixel.");
        Assert.That(MinimumOrbitalClearance(manifest), Is.GreaterThan(0), "Float positions must retain positive clearance.");
        TestContext.Progress.WriteLine($"Dense universe: {manifest.Bounds}; maximum projected float step {maximumProjectedStep:F4}.");
    }

    [TestCase(0, 1)]
    [TestCase(0, 2)]
    [TestCase(1, 2)]
    public void PlanetSelectionRequiresAnOrdinarySizeToFillTheQuota(int sunSize, int onlyPlanetSize)
    {
        Assert.Throws<ArgumentException>(() => SelectedPreset(sunSize, 7, 0, onlyPlanetSize));
    }

    [TestCase("systems")]
    [TestCase("moons")]
    [TestCase("sizes")]
    [TestCase("orbs")]
    public void UltraLargeIsRejectedThroughoutThePreset(string field)
    {
        var document = PresetDocument();
        if (field == "sizes") document[field] = new JArray("ultra_large");
        else if (field == "orbs") document[field]![0]!["sizes"] = new JArray("ultra_large");
        else document[field]!["ultra_large"] = new JArray(0, 0);
        Assert.Throws<ArgumentException>(() => UniversePreset.Parse(document.ToString()));
    }

    [Test]
    public void StaticVariantsExhaustAllNineBeforeRepeating()
    {
        var manifest = Generate();
        var counts = new int[manifest.Orbs.Length, UniverseGenerator.VariantCount];
        foreach (var body in manifest.Bodies)
        {
            var least = int.MaxValue;
            for (var frame = 0; frame < UniverseGenerator.VariantCount; frame++) least = Math.Min(least, counts[body.OrbIndex, frame]);
            Assert.That(counts[body.OrbIndex, body.FrameIndex], Is.EqualTo(least));
            counts[body.OrbIndex, body.FrameIndex]++;
        }
    }

    [TestCase("\neditor_name: unexpected\n")]
    [TestCase("\npreview: {}\n")]
    public void RuntimePresetRejectsUnconsumedMetadata(string extra)
    {
        Assert.Throws<ArgumentException>(() => UniversePreset.Parse(PresetText() + extra));
    }

    [Test]
    public void InvalidRangesAndVersionAreRejectedBeforeGeneration()
    {
        var source = PresetText();
        Assert.Throws<ArgumentException>(() => UniversePreset.Parse(source.Replace("version: 1", "version: 2")));
        Assert.Throws<ArgumentException>(() => UniversePreset.Parse(source.Replace("planets: [5,7]", "planets: [7,5]")));
        Assert.Throws<ArgumentException>(() => UniversePreset.Parse(source + "\nlargest_sun_diameter: 4096\n"));
    }

    [Test]
    public void ChangesToConsumedInputsChangeTheCompatibilityIdentity()
    {
        var source = PresetDocument();
        var first = UniversePreset.Parse(source.ToString());
        source["margin"] = (double)source["margin"]! + 250;
        var second = UniversePreset.Parse(source.ToString());
        Assert.That(second.Identity, Is.Not.EqualTo(first.Identity));
        var original = UniverseGenerator.Generate(first);
        var expanded = UniverseGenerator.Generate(second);
        Assert.That(expanded.Bounds.X, Is.EqualTo(original.Bounds.X + 500).Within(0.03));
        for (var i = 0; i < original.Bodies.Length; i++)
            Assert.That(expanded.Bodies[i].CoreRadius, Is.EqualTo(original.Bodies[i].CoreRadius));
    }

    [Test]
    public void CountRangesCannotExceedTheNetworkBodyBudget()
    {
        var oversized = PresetText().Replace("small: [3,3]", "small: [99,99]").Replace("planets: [5,7]", "planets: [30,30]");
        Assert.Throws<ArgumentException>(() => UniversePreset.Parse(oversized));
    }

    private static double MinimumOrbitalClearance(UniverseManifest manifest)
    {
        const double factor = 0.30;
        var familyRadii = new double[manifest.Bodies.Length];
        var previousMoonOrbits = new double[manifest.Bodies.Length];
        var previousMoonRadii = new double[manifest.Bodies.Length];
        var minimum = double.PositiveInfinity;
        foreach (var body in manifest.Bodies)
        {
            if (body.Role == UniverseBodyRole.Planet) familyRadii[body.Id] = body.CoreRadius;
            if (body.Role != UniverseBodyRole.Moon) continue;
            var planet = manifest.Bodies[body.ParentId];
            var orbit = Distance(body.Position, planet.Position) * factor;
            minimum = Math.Min(minimum, orbit - planet.CoreRadius - body.CoreRadius);
            if (previousMoonOrbits[planet.Id] > 0)
                minimum = Math.Min(minimum, orbit - previousMoonOrbits[planet.Id] - previousMoonRadii[planet.Id] - body.CoreRadius);
            previousMoonOrbits[planet.Id] = orbit;
            previousMoonRadii[planet.Id] = body.CoreRadius;
            familyRadii[planet.Id] = Math.Max(familyRadii[planet.Id], orbit + body.CoreRadius);
        }
        var previousPlanetOrbits = new double[manifest.Systems.Length];
        var previousFamilyRadii = new double[manifest.Systems.Length];
        foreach (var body in manifest.Bodies)
        {
            if (body.Role != UniverseBodyRole.Planet) continue;
            var sun = manifest.Bodies[body.ParentId];
            var orbit = Distance(body.Position, sun.Position) * factor;
            var family = familyRadii[body.Id];
            minimum = Math.Min(minimum, orbit - family - sun.CoreRadius);
            if (previousPlanetOrbits[body.SystemId] > 0)
                minimum = Math.Min(minimum, orbit - previousPlanetOrbits[body.SystemId] - family - previousFamilyRadii[body.SystemId]);
            previousPlanetOrbits[body.SystemId] = orbit;
            previousFamilyRadii[body.SystemId] = family;
        }
        return minimum;
    }

    private static double Distance(Vector2 first, Vector2 second)
    {
        var dx = (double)first.X - second.X;
        var dy = (double)first.Y - second.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static UniversePreset SelectedPreset(int sunSize, int planetCount, int moonCount, params int[] allowedSizes)
    {
        var document = PresetDocument();
        foreach (var name in SizeNames)
        {
            document["systems"]![name] = new JArray(0, 0);
            document["moons"]![name] = new JArray(moonCount, moonCount);
        }
        document["systems"]![SizeNames[sunSize]] = new JArray(1, 1);
        document["planets"] = new JArray(planetCount, planetCount);
        var sizes = new JArray();
        foreach (var size in allowedSizes) sizes.Add(SizeNames[size]);
        document["sizes"] = sizes;
        return UniversePreset.Parse(document.ToString());
    }

    private static JObject PresetDocument()
    {
        var parsed = YamlParser.ParseToken(PresetText(), "universe-test-preset");
        Assert.That(parsed.IsSuccess, Is.True);
        return (JObject)parsed.Value!;
    }

    private static UniverseManifest Generate() => UniverseGenerator.Generate(UniversePreset.Parse(PresetText()));
    private static string PresetText() => File.ReadAllText(RepositoryFile("sMPGWM.Game/assets/game_data/orb_preset.yml"));
    private static string RepositoryFile(string relative)
    {
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory != null)
        {
            var candidate = Path.Combine(directory.FullName, relative);
            if (File.Exists(candidate)) return candidate;
            directory = directory.Parent;
        }
        throw new FileNotFoundException(relative);
    }
}
