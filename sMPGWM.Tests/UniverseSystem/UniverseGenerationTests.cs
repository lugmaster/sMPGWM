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
    public void StandardPresetUsesSmall11DiskWithDarkCelestialInItsMediumSystem()
    {
        var preset = UniversePreset.Parse(PresetText());
        var manifest = UniverseGenerator.Generate(preset);
        Assert.That(preset.Name, Is.EqualTo("small_1.1"));
        Assert.That(preset.Layout, Is.EqualTo("disk"));
        Assert.That(manifest.Systems, Has.Length.EqualTo(5));
        var small = 0;
        var medium = 0;
        foreach (var system in manifest.Systems)
        {
            var sun = manifest.Bodies[system.SunId];
            if (sun.Radius * 2 == 2896) small++;
            else if (sun.Radius * 2 == 3547) medium++;
            else Assert.Fail("small_1.1 must contain only small and medium systems.");
        }
        Assert.That(small, Is.EqualTo(4));
        Assert.That(medium, Is.EqualTo(1));
        AssertDarkCelestialInMediumSystems(manifest);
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
            if (body.Role == UniverseBodyRole.Sun) largestSun = Math.Max(largestSun, 2 * body.Radius);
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
    }

    [Test]
    public void DefaultPresetBodiesDoNotOverlapInCanonicalWorldSpace()
    {
        var manifest = Generate();
        for (var i = 0; i < manifest.Bodies.Length; i++)
        {
            var first = manifest.Bodies[i];
            for (var j = 0; j < i; j++)
            {
                var second = manifest.Bodies[j];
                if (first.SystemId != second.SystemId) continue;
                Assert.That(first.Position.DistanceTo(second.Position),
                    Is.GreaterThan(first.Radius + second.Radius), $"bodies {first.Id} and {second.Id} overlap");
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
            var size = Array.IndexOf(PlanetDiameters, (int)(body.Radius * 2));
            Assert.That(size, Is.InRange(0, sunSize + 1));
            Assert.That(body.Radius, Is.LessThan(manifest.Bodies[body.ParentId].Radius));
            if (size > sunSize) larger++;
        }
        Assert.That(planets, Is.EqualTo(count));
        Assert.That(larger, Is.EqualTo(count * 3 / 10));
    }

    [TestCase(0, 3260)]
    [TestCase(1, 3858)]
    [TestCase(2, 4373)]
    public void FirstMoonRetainsTheAcceptedCanonicalOrbit(int size, double orbit)
    {
        var manifest = UniverseGenerator.Generate(SelectedPreset(size, 1, 1, size));
        var planet = manifest.Bodies[1];
        var moon = manifest.Bodies[2];
        Assert.That(moon.Role, Is.EqualTo(UniverseBodyRole.Moon));
        Assert.That(moon.ParentId, Is.EqualTo(planet.Id));
        Assert.That(Distance(planet.Position, moon.Position), Is.EqualTo(orbit).Within(.01));
        Assert.That(orbit - planet.Radius - moon.Radius, Is.GreaterThan(1000));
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
        TestContext.Progress.WriteLine($"Dense universe: {manifest.Bounds}; maximum coordinate float step {maximumCoordinateStep:F4}.");
    }

    [TestCase(0, 1)]
    [TestCase(0, 2)]
    [TestCase(1, 2)]
    public void PlanetSelectionRequiresAnOrdinarySizeToFillTheQuota(int sunSize, int onlyPlanetSize)
    {
        Assert.Throws<ArgumentException>(() => SelectedPreset(sunSize, 7, 0, onlyPlanetSize));
    }

    [TestCase("Systems")]
    [TestCase("Moons")]
    [TestCase("Sizes")]
    [TestCase("Celestials")]
    public void UltraLargeIsRejectedThroughoutThePreset(string field)
    {
        var document = PresetDocument();
        if (field == "Sizes") document[field] = new JArray("ultra_large");
        else if (field == "Celestials") document[field]![0]!["Sizes"] = new JArray("ultra_large");
        else document[field]!["ultra_large"] = new JArray(0, 0);
        Assert.Throws<ArgumentException>(() => UniversePreset.Parse(document.ToString()));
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

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void CelestialNamesAreRequiredAndCannotBeBlank(string? name)
    {
        var document = PresetDocument();
        var celestial = (JObject)document["Celestials"]![0]!;
        if (name == null) celestial.Remove("Name");
        else celestial["Name"] = name;
        Assert.Throws<ArgumentException>(() => UniversePreset.Parse(document.ToString()));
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

    [TestCase("missing")]
    [TestCase("string")]
    [TestCase("number")]
    [TestCase("null")]
    public void StationEligibilityRequiresAnExplicitBoolean(string invalid)
    {
        var document = PresetDocument();
        var celestial = (JObject)document["Celestials"]![0]!;
        if (invalid == "missing") celestial.Remove("SupportsSpaceStation");
        else celestial["SupportsSpaceStation"] = invalid switch
        {
            "string" => new JValue("true"),
            "number" => new JValue(1),
            _ => JValue.CreateNull()
        };
        Assert.Throws<ArgumentException>(() => UniversePreset.Parse(document.ToString()));
    }

    [Test]
    public void BundledStationEligibilityPreservesTheAuthoredPlanetSelection()
    {
        var preset = UniversePreset.Parse(PresetText());
        foreach (var celestial in preset.Celestials)
            Assert.That(celestial.SupportsSpaceStation, Is.EqualTo(celestial.GameType is not ("dark" or "lava" or "sun")), celestial.Id);
    }

    [TestCase("\neditor_name: unexpected\n")]
    [TestCase("\npreview: {}\n")]
    public void RuntimePresetRejectsUnconsumedMetadata(string extra)
    {
        var source = PresetDocument();
        var parsedExtra = YamlParser.ParseToken(extra, "unconsumed-universe-metadata");
        Assert.That(parsedExtra.IsSuccess, Is.True);
        foreach (var property in ((JObject)parsedExtra.Value!).Properties())
            source.Add(property.Name, property.Value.DeepClone());
        Assert.Throws<ArgumentException>(() => UniversePreset.Parse(source.ToString()));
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
        var repeated = UniverseGenerator.Generate(UniversePreset.Parse(source.ToString()));
        Assert.That(repeated.Bodies, Is.EqualTo(expanded.Bodies));
        Assert.That(repeated.Systems, Is.EqualTo(expanded.Systems));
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

    [TestCase("disk")]
    [TestCase("gaussian")]
    [TestCase("spiral")]
    [TestCase("ring")]
    public void EveryLayoutIsDeterministicTrimmedAndClear(string layout)
    {
        foreach (var seed in new long[] { -8, 1, 2, 42 })
        {
            var document = PresetDocument();
            document["Layout"] = layout;
            document["Seed"] = seed;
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
    }

    [TestCase(0.01f)]
    [TestCase(0.15f)]
    [TestCase(0.4f)]
    [TestCase(0.85f)]
    [TestCase(1f)]
    public void ConfiguredParallaxDoesNotChangeTheCanonicalUniverse(float factor)
    {
        var originalFactor = GameConfig.CelestialParallaxFactor;
        var property = typeof(GameConfig).GetProperty(nameof(GameConfig.CelestialParallaxFactor))!;
        try
        {
            property.SetValue(null, 0.4f);
            var original = Generate();
            property.SetValue(null, factor);
            var manifest = Generate();
            Assert.That(SpaceLayerOrder.Default.CelestialParallaxFactor, Is.EqualTo(factor));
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
            AssertBodiesDoNotOverlap(manifest);
            Assert.That(MinimumOrbitalClearance(manifest), Is.GreaterThan(0.9));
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

    [TestCase("")]
    [TestCase("UpperCase")]
    [TestCase("two words")]
    public void InvalidGameTypesAreRejected(string gameType)
    {
        var document = PresetDocument();
        ((JArray)document["Celestials"]!)[0]["GameType"] = gameType;
        Assert.Throws<ArgumentException>(() => UniversePreset.Parse(document.ToString()));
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
            Assert.That(Distance(first.Position, second.Position),
                Is.GreaterThan(first.Radius + second.Radius), $"Bodies {i} and {j} overlap.");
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

    private static JObject PresetDocument()
    {
        var parsed = YamlParser.ParseToken(PresetText(), "universe-test-preset");
        Assert.That(parsed.IsSuccess, Is.True);
        return (JObject)parsed.Value!;
    }

    private static UniverseManifest Generate() => UniverseGenerator.Generate(UniversePreset.Parse(PresetText()));
    private static string PresetText() => UniverseSizeCatalog.ComposePresetDocument(
        File.ReadAllText(RepositoryFile("sMPGWM.Game/assets/game_data/entities/worlds/universe.yml")),
        File.ReadAllText(RepositoryFile("sMPGWM.Game/assets/game_data/entities/worlds/celestial_definitions.yml")), "small");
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
