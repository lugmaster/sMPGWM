using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.ParallaxSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.UniverseSystem;

public sealed class UniverseGenerationTests
{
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
        Assert.That(largestSun, Is.EqualTo(4096));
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
        Assert.That(first.Bodies, Has.Length.EqualTo(74));
    }

    [TestCase(0, 36, 8)]
    [TestCase(1, 52, 14)]
    [TestCase(2, 72, 22)]
    [TestCase(3, 96, 32)]
    public void EverySizeHasSunLargerThanPlanetAndParentScaledMoons(int size, int sunRadius, int planetRadius)
    {
        var preset = UniversePreset.Parse(PresetText());
        foreach (var range in preset.Systems) Array.Clear(range);
        Array.Fill(preset.Systems[size], 1);
        Array.Fill(preset.Sizes, size);
        Array.Fill(preset.Planets, 3);
        Array.Fill(preset.Moons[size], 3);
        foreach (var orb in preset.Orbs)
            if (Array.IndexOf(orb.Roles, UniverseBodyRole.Moon) >= 0) Array.Fill(orb.Sizes, size);

        var manifest = UniverseGenerator.Generate(preset);
        var moonCount = 0;
        foreach (var body in manifest.Bodies)
        {
            if (body.Role == UniverseBodyRole.Sun) continue;
            var parent = manifest.Bodies[body.ParentId];
            Assert.That(parent.CoreRadius, Is.GreaterThan(body.CoreRadius), $"body {body.Id} must be smaller than its parent");
            if (body.Role == UniverseBodyRole.Planet)
            {
                Assert.That(body.CoreRadius / parent.CoreRadius, Is.EqualTo((double)planetRadius / sunRadius).Within(1e-6));
                continue;
            }
            moonCount++;
            Assert.That(parent.Role, Is.EqualTo(UniverseBodyRole.Planet));
            Assert.That(body.CoreRadius / parent.CoreRadius, Is.EqualTo(0.27).Within(1e-6));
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
                Assert.That(first.Position.DistanceTo(second.Position) * factor,
                    Is.GreaterThan(first.Radius + second.Radius), $"bodies {first.Id} and {second.Id} overlap");
            }
        }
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
        Assert.Throws<ArgumentException>(() => UniversePreset.Parse(source.Replace("largest_sun_diameter: 4096", "largest_sun_diameter: -1")));
    }

    [Test]
    public void ChangesToConsumedInputsChangeTheCompatibilityIdentity()
    {
        var source = PresetText();
        var first = UniversePreset.Parse(source);
        var second = UniversePreset.Parse(source.Replace("largest_sun_diameter: 4096", "largest_sun_diameter: 2048"));
        Assert.That(second.Identity, Is.Not.EqualTo(first.Identity));
        var scaled = UniverseGenerator.Generate(second);
        Assert.That(scaled.Bounds.X, Is.EqualTo(UniverseGenerator.Generate(first).Bounds.X / 2).Within(0.01));
    }

    [Test]
    public void CountRangesCannotExceedTheNetworkBodyBudget()
    {
        var oversized = PresetText().Replace("small: [3,3]", "small: [99,99]").Replace("planets: [5,7]", "planets: [30,30]");
        Assert.Throws<ArgumentException>(() => UniversePreset.Parse(oversized));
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
