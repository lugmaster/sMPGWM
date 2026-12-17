using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.ParallaxSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.UniverseSystem;

[NonParallelizable]
public sealed class UniverseGenerationTests
{
    private static readonly string[] SizeNames = ["small", "medium", "large"];
    private static readonly int[] PlanetDiameters = [2048, 2423, 2747];

    [Test]
    public void DefaultDiskSpawnsAtTheNearestPlanetToTheLowerLeft()
    {
        var preset = UniversePreset.Parse(PresetText());
        Assert.That(preset.Name, Is.EqualTo("small_1.1"));
        Assert.That(preset.Layout, Is.EqualTo("disk"));
        var manifest = UniverseGenerator.Generate(preset);
        var corner = new Vector2(0, manifest.Bounds.Y);
        var nearest = -1;
        var distance = double.PositiveInfinity;
        foreach (var body in manifest.Bodies)
        {
            if (body.Role != UniverseBodyRole.Planet) continue;
            var dx = (double)body.Position.X - corner.X;
            var dy = (double)body.Position.Y - corner.Y;
            if (dx * dx + dy * dy < distance) { nearest = body.Id; distance = dx * dx + dy * dy; }
        }
        Assert.That(manifest.SpawnBodyId, Is.EqualTo(nearest));
        Assert.That(manifest.SpawnPosition, Is.EqualTo(manifest.Bodies[nearest].Position));
        AssertDarkCelestialInMediumSystems(manifest);
        Assert.That(MinimumOrbitalClearance(manifest), Is.GreaterThan(.9));
    }

    [TestCase(0, 2896, 2048, 558, 3260)]
    [TestCase(1, 3547, 2423, 661, 3858)]
    [TestCase(2, 4096, 2747, 749, 4373)]
    public void EachSystemSizeScalesMoonsAndKeepsOrbitsClear(int size, int sunDiameter, int planetDiameter,
        int moonDiameter, int firstOrbit)
    {
        var preset = SelectedPreset(size, 3, 3, size);
        foreach (var celestial in preset.Celestials)
            if (Array.IndexOf(celestial.Roles, UniverseBodyRole.Moon) >= 0) Array.Fill(celestial.Sizes, size);

        var manifest = UniverseGenerator.Generate(preset);
        var moonCount = 0;
        foreach (var body in manifest.Bodies)
        {
            if (body.Role == UniverseBodyRole.Sun)
            {
                Assert.That(body.Radius * 2, Is.EqualTo(sunDiameter));
                Assert.That(body.Radius * 2, Is.GreaterThan(2747), "Every sun must exceed the largest planet.");
                continue;
            }
            var parent = manifest.Bodies[body.ParentId];
            Assert.That(parent.Radius, Is.GreaterThan(body.Radius), $"body {body.Id} must be smaller than its parent");
            if (body.Role == UniverseBodyRole.Planet)
            {
                Assert.That(body.Radius * 2, Is.EqualTo(planetDiameter));
                continue;
            }
            moonCount++;
            Assert.That(parent.Role, Is.EqualTo(UniverseBodyRole.Planet));
            Assert.That(body.Radius * 2, Is.EqualTo(moonDiameter));
            Assert.That(body.Radius * 2, Is.EqualTo(Math.Round(parent.Radius * 2 * 1737.4 / 6371)));
            Assert.That(manifest.Celestials[body.CelestialIndex].Sizes, Does.Contain(size));
        }
        Assert.That(moonCount, Is.EqualTo(9));
        Assert.That(Distance(manifest.Bodies[1].Position, manifest.Bodies[2].Position), Is.EqualTo(firstOrbit).Within(.01));
        Assert.That(MinimumOrbitalClearance(manifest), Is.GreaterThan(.9));
    }

    [TestCase(0, 3)]
    [TestCase(0, 4)]
    [TestCase(1, 7)]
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
            var size = Array.IndexOf(PlanetDiameters, (int)(body.Radius * 2));
            Assert.That(size, Is.InRange(0, sunSize + 1));
            Assert.That(body.Radius, Is.LessThan(manifest.Bodies[body.ParentId].Radius));
            if (size > sunSize) larger++;
        }
        Assert.That(planets, Is.EqualTo(count));
        Assert.That(larger, Is.EqualTo(count * 3 / 10));
        Assert.That(MinimumOrbitalClearance(manifest), Is.GreaterThan(.9));
    }

    [Test]
    public void LargestSupportedDenseLayoutRetainsWorldUnitCoordinatePrecision()
    {
        var preset = SelectedPreset(2, 30, 10, 0, 1, 2);
        Array.Fill(preset.Systems[2], 12);
        var manifest = UniverseGenerator.Generate(preset);
        Assert.That(manifest.Bodies, Has.Length.EqualTo(3972));
        var maximumCoordinateStep = 0d;
        foreach (var body in manifest.Bodies)
        {
            Assert.That(body.Position.IsFinite(), Is.True);
            maximumCoordinateStep = Math.Max(maximumCoordinateStep,
                Math.Max(MathF.BitIncrement(body.Position.X) - body.Position.X,
                    MathF.BitIncrement(body.Position.Y) - body.Position.Y));
        }
        Assert.That(maximumCoordinateStep, Is.LessThanOrEqualTo(1), "World-coordinate quantization must not exceed one world unit.");
        Assert.That(MinimumOrbitalClearance(manifest), Is.GreaterThan(0), "Float positions must retain positive clearance.");
    }

    [Test]
    public void PlanetSelectionRequiresAnOrdinarySizeToFillTheQuota()
    {
        Assert.Throws<ArgumentException>(() => SelectedPreset(0, 7, 0, 1));
    }

    [Test]
    public void StaticVariantsExhaustAllNineBeforeRepeating()
    {
        var manifest = Generate();
        var counts = new int[manifest.Celestials.Length, UniverseGenerator.VariantCount];
        foreach (var body in manifest.Bodies)
        {
            var least = int.MaxValue;
            for (var frame = 0; frame < UniverseGenerator.VariantCount; frame++) least = Math.Min(least, counts[body.CelestialIndex, frame]);
            Assert.That(counts[body.CelestialIndex, body.FrameIndex], Is.EqualTo(least));
            counts[body.CelestialIndex, body.FrameIndex]++;
        }
    }

    [Test]
    public void CelestialsRequireNamesGameTypesAndExplicitStationEligibility()
    {
        var document = PresetDocument();
        void Reject(string field, JToken? invalid)
        {
            var copy = (JObject)document.DeepClone();
            var row = (JObject)copy["Celestials"]![0]!;
            if (invalid == null) row.Remove(field);
            else row[field] = invalid;
            Assert.Throws<ArgumentException>(() => UniversePreset.Parse(copy.ToString()), $"Invalid {field} '{invalid}'");
        }

        Reject("Name", "   ");
        Reject("GameType", "UpperCase");
        Reject("GameType", "two words");
        Reject("SupportsSpaceStation", null);
        Reject("SupportsSpaceStation", "true");
        Reject("Sizes", new JArray("ultra_large"));
    }

    [Test]
    public void NamedPresetsSharingOneSceneRemainDistinctDuringGeneration()
    {
        var document = PresetDocument();
        var rows = (JArray)document["Celestials"]!;
        var first = (JObject)rows[0]!.DeepClone();
        var second = (JObject)first.DeepClone();
        first["Name"] = "Dark Celestial";
        first["Weight"] = 1;
        second["Id"] = "11111111111111111111111111111111";
        second["Name"] = "Amber Like";
        second["Weight"] = 1;
        second["Colors"]![0] = "#ffbb44ff";
        JObject? sun = null;
        foreach (var row in rows)
            if ((string?)row["SceneType"] == "star") { sun = (JObject)row.DeepClone(); break; }
        Assert.That(sun, Is.Not.Null);
        document["Celestials"] = new JArray(first, second, sun);
        document["Systems"] = new JObject
        {
            ["small"] = new JArray(0, 0), ["medium"] = new JArray(1, 1), ["large"] = new JArray(0, 0)
        };
        document["Planets"] = new JArray(2, 2);
        foreach (var size in SizeNames) document["Moons"]![size] = new JArray(0, 0);
        var manifest = UniverseGenerator.Generate(UniversePreset.Parse(document.ToString()));
        var firstPlanet = manifest.Bodies[1];
        var secondPlanet = manifest.Bodies[2];
        var firstCelestial = manifest.Celestials[firstPlanet.CelestialIndex];
        var secondCelestial = manifest.Celestials[secondPlanet.CelestialIndex];
        Assert.Multiple(() =>
        {
            Assert.That(firstPlanet.Role, Is.EqualTo(UniverseBodyRole.Planet));
            Assert.That(secondPlanet.Role, Is.EqualTo(UniverseBodyRole.Planet));
            Assert.That(firstPlanet.CelestialIndex, Is.Not.EqualTo(secondPlanet.CelestialIndex));
            Assert.That(firstCelestial.Id, Is.EqualTo((string)first["Id"]!));
            Assert.That(firstCelestial.Name, Is.EqualTo("Dark Celestial"));
            Assert.That(secondCelestial.Id, Is.EqualTo((string)second["Id"]!));
            Assert.That(secondCelestial.Name, Is.EqualTo("Amber Like"));
            Assert.That(firstCelestial.SceneType, Is.EqualTo(secondCelestial.SceneType));
            Assert.That(firstCelestial.ScenePath, Is.EqualTo(secondCelestial.ScenePath));
            Assert.That(firstCelestial.Colors, Is.Not.EqualTo(secondCelestial.Colors));
        });
    }

    [Test]
    public void RenamingACelestialChangesCompatibilityButPreservesGeneratedWorld()
    {
        var document = PresetDocument();
        var original = UniversePreset.Parse(document.ToString());
        foreach (JObject celestial in (JArray)document["Celestials"]!)
            if ((string)celestial["Id"]! == original.Celestials[0].Id)
                celestial["Name"] = "Renamed gameplay type";
        var renamed = UniversePreset.Parse(document.ToString());
        var first = UniverseGenerator.Generate(original);
        var second = UniverseGenerator.Generate(renamed);
        Assert.Multiple(() =>
        {
            Assert.That(renamed.Identity, Is.Not.EqualTo(original.Identity));
            Assert.That(renamed.LayoutSeed, Is.EqualTo(original.LayoutSeed));
            Assert.That(second.Bodies, Is.EqualTo(first.Bodies));
            Assert.That(second.Systems, Is.EqualTo(first.Systems));
            Assert.That(second.Bounds, Is.EqualTo(first.Bounds));
            Assert.That(second.SpawnBodyId, Is.EqualTo(first.SpawnBodyId));
            Assert.That(second.Celestials[0].Id, Is.EqualTo(first.Celestials[0].Id));
            Assert.That(second.Celestials[0].Name, Is.EqualTo("Renamed gameplay type"));
        });
    }

    [Test]
    public void StationEligibilityChangesCompatibilityWithoutChangingCelestialGeneration()
    {
        var document = PresetDocument();
        var original = UniversePreset.Parse(document.ToString());
        foreach (JObject celestial in (JArray)document["Celestials"]!)
            celestial["SupportsSpaceStation"] = !(bool)celestial["SupportsSpaceStation"]!;
        var changed = UniversePreset.Parse(document.ToString());
        var first = UniverseGenerator.Generate(original);
        var second = UniverseGenerator.Generate(changed);
        Assert.Multiple(() =>
        {
            Assert.That(changed.Identity, Is.Not.EqualTo(original.Identity));
            Assert.That(changed.LayoutSeed, Is.EqualTo(original.LayoutSeed));
            Assert.That(second.Bodies, Is.EqualTo(first.Bodies));
            Assert.That(second.Systems, Is.EqualTo(first.Systems));
            Assert.That(second.Bounds, Is.EqualTo(first.Bounds));
            Assert.That(second.SpawnBodyId, Is.EqualTo(first.SpawnBodyId));
        });
        for (var i = 0; i < original.Celestials.Length; i++)
            Assert.That(changed.Celestials[i].SupportsSpaceStation, Is.EqualTo(!original.Celestials[i].SupportsSpaceStation));
    }

    [Test]
    public void BundledStationEligibilityPreservesTheAuthoredPlanetSelection()
    {
        var preset = UniversePreset.Parse(PresetText());
        foreach (var celestial in preset.Celestials)
            Assert.That(celestial.SupportsSpaceStation, Is.EqualTo(celestial.GameType is not ("dark" or "lava" or "sun")), celestial.Id);
    }

    [Test]
    public void InvalidRangesAndVersionAreRejectedBeforeGeneration()
    {
        var source = PresetDocument();
        source["Version"] = 3;
        Assert.Throws<ArgumentException>(() => UniversePreset.Parse(source.ToString()));
        source = PresetDocument();
        source["Planets"] = new JArray(7, 5);
        Assert.Throws<ArgumentException>(() => UniversePreset.Parse(source.ToString()));
        source = PresetDocument();
        source["largest_sun_diameter"] = 4096;
        Assert.Throws<ArgumentException>(() => UniversePreset.Parse(source.ToString()));
    }

    [Test]
    public void ChangesToConsumedInputsChangeTheCompatibilityIdentity()
    {
        var source = PresetDocument();
        var first = UniversePreset.Parse(source.ToString());
        source["Margin"] = (double)source["Margin"]! + 250;
        var second = UniversePreset.Parse(source.ToString());
        Assert.That(second.Identity, Is.Not.EqualTo(first.Identity));
        Assert.That(second.LayoutSeed, Is.Not.EqualTo(first.LayoutSeed));
        var expanded = UniverseGenerator.Generate(second);
        AssertTrimmedBounds(expanded, second.Margin);
    }

    [Test]
    public void CountRangesCannotExceedTheNetworkBodyBudget()
    {
        var oversized = PresetDocument();
        oversized["Systems"]!["small"] = new JArray(99, 99);
        oversized["Planets"] = new JArray(30, 30);
        Assert.Throws<ArgumentException>(() => UniversePreset.Parse(oversized.ToString()));
    }

    [TestCase("disk", 1729, false)]
    [TestCase("gaussian", -4821, true)]
    [TestCase("spiral", 0, true)]
    [TestCase("ring", 9001, false)]
    public void LayoutAndCelestialSelectionAreDeterministicTrimmedAndClear(string layout, long seed, bool weighted)
    {
        var document = PresetDocument();
        document["Layout"] = layout;
        document["Seed"] = seed;
        if (weighted)
        {
            var weight = 1;
            foreach (JObject celestial in (JArray)document["Celestials"]!) celestial["Weight"] = weight++;
        }
        var preset = UniversePreset.Parse(document.ToString());
        var first = UniverseGenerator.Generate(preset);
        var second = UniverseGenerator.Generate(UniversePreset.Parse(document.ToString()));
        Assert.Multiple(() =>
        {
            Assert.That(second.Identity, Is.EqualTo(first.Identity));
            Assert.That(second.Bounds, Is.EqualTo(first.Bounds));
            Assert.That(second.SpawnBodyId, Is.EqualTo(first.SpawnBodyId));
            Assert.That(second.SpawnPosition, Is.EqualTo(first.SpawnPosition));
            Assert.That(second.Bodies, Is.EqualTo(first.Bodies));
            Assert.That(second.Systems, Is.EqualTo(first.Systems));
        });
        AssertDarkCelestialInMediumSystems(first);
        AssertTrimmedBounds(first, preset.Margin);
        AssertBodiesDoNotOverlap(first);
    }

    [Test]
    public void ChangingParallaxBetweenExtremesPreservesCanonicalUniverse()
    {
        var originalFactor = GameConfig.CelestialParallaxFactor;
        var property = typeof(GameConfig).GetProperty(nameof(GameConfig.CelestialParallaxFactor))!;
        try
        {
            property.SetValue(null, .01f);
            var original = Generate();
            property.SetValue(null, 1f);
            var manifest = Generate();
            Assert.That(SpaceLayerOrder.Default.CelestialParallaxFactor, Is.EqualTo(1f));
            Assert.Multiple(() =>
            {
                Assert.That(manifest.Identity, Is.EqualTo(original.Identity));
                Assert.That(manifest.Seed, Is.EqualTo(original.Seed));
                Assert.That(manifest.Bounds, Is.EqualTo(original.Bounds));
                Assert.That(manifest.SpawnBodyId, Is.EqualTo(original.SpawnBodyId));
                Assert.That(manifest.SpawnPosition, Is.EqualTo(original.SpawnPosition));
                Assert.That(manifest.Bodies, Is.EqualTo(original.Bodies));
                Assert.That(manifest.Systems, Is.EqualTo(original.Systems));
            });
        }
        finally
        {
            property.SetValue(null, originalFactor);
        }
    }

    [Test]
    public void RequiredGameTypeSelectsEligibleVisualDefinitionsDeterministically()
    {
        var document = PresetDocument();
        document["RequiredPlanets"]!["medium"] = "terran";
        var preset = UniversePreset.Parse(document.ToString());
        var first = UniverseGenerator.Generate(preset);
        var second = UniverseGenerator.Generate(preset);
        Assert.That(second.Bodies, Is.EqualTo(first.Bodies));
        foreach (var system in first.Systems)
        {
            if (first.Bodies[system.SunId].Radius * 2 != 3547) continue;
            var planet = first.Bodies[system.SunId + 1];
            Assert.That(first.Celestials[planet.CelestialIndex].GameType, Is.EqualTo("terran"));
        }
        var originalIdentity = preset.Identity;
        ((JArray)document["Celestials"]!)[0]["GameType"] = "different_type";
        Assert.That(UniversePreset.Parse(document.ToString()).Identity, Is.Not.EqualTo(originalIdentity));
    }

    [TestCase("unknown-celestial")]
    [TestCase("sun-only")]
    [TestCase("unavailable-size")]
    [TestCase("missing-system")]
    public void ImpossibleRequiredPlanetsAreRejected(string failure)
    {
        var document = PresetDocument();
        const string darkCelestial = "dark_celestial";
        if (failure == "unknown-celestial") document["RequiredPlanets"]!["medium"] = new string('f', 32);
        else if (failure == "sun-only") document["RequiredPlanets"]!["medium"] = "sun";
        else if (failure == "missing-system") document["Systems"]!["medium"] = new JArray(0, 0);
        else
        {
            foreach (var celestial in (JArray)document["Celestials"]!)
                if ((string)celestial["Id"]! == darkCelestial) celestial["Sizes"] = new JArray("large");
        }
        Assert.Throws<ArgumentException>(() => UniversePreset.Parse(document.ToString()));
    }

    private static void AssertDarkCelestialInMediumSystems(UniverseManifest manifest)
    {
        foreach (var system in manifest.Systems)
        {
            if (manifest.Bodies[system.SunId].Radius * 2 != 3547) continue;
            var count = 0;
            foreach (var body in manifest.Bodies)
                if (body.SystemId == system.Id && body.Role == UniverseBodyRole.Planet &&
                    manifest.Celestials[body.CelestialIndex].Id == "dark_celestial") count++;
            Assert.That(count, Is.GreaterThanOrEqualTo(1), $"Medium system {system.Id} requires a Dark Celestial planet.");
        }
    }

    private static void AssertBodiesDoNotOverlap(UniverseManifest manifest)
    {
        for (var i = 0; i < manifest.Bodies.Length; i++)
        for (var j = 0; j < i; j++)
        {
            var first = manifest.Bodies[i];
            var second = manifest.Bodies[j];
            if (!(Distance(first.Position, second.Position) > first.Radius + second.Radius))
                Assert.Fail($"Bodies {i} and {j} overlap.");
        }
        for (var i = 0; i < manifest.Systems.Length; i++)
        for (var j = 0; j < i; j++)
            Assert.That(Distance(manifest.Systems[i].Position, manifest.Systems[j].Position),
                Is.GreaterThan(manifest.Systems[i].Radius + manifest.Systems[j].Radius));
    }

    private static void AssertTrimmedBounds(UniverseManifest manifest, double margin)
    {
        var left = double.PositiveInfinity;
        var top = double.PositiveInfinity;
        var right = double.NegativeInfinity;
        var bottom = double.NegativeInfinity;
        foreach (var system in manifest.Systems)
        {
            left = Math.Min(left, (double)system.Position.X - system.Radius);
            top = Math.Min(top, (double)system.Position.Y - system.Radius);
            right = Math.Max(right, (double)system.Position.X + system.Radius);
            bottom = Math.Max(bottom, (double)system.Position.Y + system.Radius);
        }
        var tolerance = 2 * Math.Max(MathF.BitIncrement(manifest.Bounds.X) - manifest.Bounds.X,
            MathF.BitIncrement(manifest.Bounds.Y) - manifest.Bounds.Y) + 0.01;
        Assert.Multiple(() =>
        {
            Assert.That(left, Is.EqualTo(margin).Within(tolerance));
            Assert.That(top, Is.EqualTo(margin).Within(tolerance));
            Assert.That(right, Is.EqualTo(manifest.Bounds.X - margin).Within(tolerance));
            Assert.That(bottom, Is.EqualTo(manifest.Bounds.Y - margin).Within(tolerance));
        });
    }

    private static double MinimumOrbitalClearance(UniverseManifest manifest)
    {
        var familyRadii = new double[manifest.Bodies.Length];
        var previousMoonOrbits = new double[manifest.Bodies.Length];
        var previousMoonRadii = new double[manifest.Bodies.Length];
        var minimum = double.PositiveInfinity;
        foreach (var body in manifest.Bodies)
        {
            if (body.Role == UniverseBodyRole.Planet) familyRadii[body.Id] = body.Radius;
            if (body.Role != UniverseBodyRole.Moon) continue;
            var planet = manifest.Bodies[body.ParentId];
            var orbit = Distance(body.Position, planet.Position);
            minimum = Math.Min(minimum, orbit - planet.Radius - body.Radius);
            if (previousMoonOrbits[planet.Id] > 0)
                minimum = Math.Min(minimum, orbit - previousMoonOrbits[planet.Id] - previousMoonRadii[planet.Id] - body.Radius);
            previousMoonOrbits[planet.Id] = orbit;
            previousMoonRadii[planet.Id] = body.Radius;
            familyRadii[planet.Id] = Math.Max(familyRadii[planet.Id], orbit + body.Radius);
        }
        var previousPlanetOrbits = new double[manifest.Systems.Length];
        var previousFamilyRadii = new double[manifest.Systems.Length];
        foreach (var body in manifest.Bodies)
        {
            if (body.Role != UniverseBodyRole.Planet) continue;
            var sun = manifest.Bodies[body.ParentId];
            var orbit = Distance(body.Position, sun.Position);
            var family = familyRadii[body.Id];
            minimum = Math.Min(minimum, orbit - family - sun.Radius);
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
        document["RequiredPlanets"] = new JObject();
        foreach (var name in SizeNames)
        {
            document["Systems"]![name] = new JArray(0, 0);
            document["Moons"]![name] = new JArray(moonCount, moonCount);
        }
        document["Systems"]![SizeNames[sunSize]] = new JArray(1, 1);
        document["Planets"] = new JArray(planetCount, planetCount);
        var sizes = new JArray();
        foreach (var size in allowedSizes) sizes.Add(SizeNames[size]);
        document["Sizes"] = sizes;
        return UniversePreset.Parse(document.ToString());
    }

    private static readonly Lazy<string> DefaultPreset = new(() => UniverseTestData.ReadPreset());
    private static readonly Lazy<JObject> Template = new(() =>
    {
        var parsed = YamlParser.ParseToken(PresetText(), "universe-test-preset");
        Assert.That(parsed.IsSuccess, Is.True);
        return (JObject)parsed.Value!;
    });

    private static JObject PresetDocument() => (JObject)Template.Value.DeepClone();
    private static string PresetText() => DefaultPreset.Value;
    private static UniverseManifest Generate() => UniverseGenerator.Generate(UniversePreset.Parse(PresetText()));
}
