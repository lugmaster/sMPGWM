using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.UniverseSystem;

// TEMPORARY-TEST: PROPOSED-UNIVERSE-SIZES-001
// Remove once universe size and parallax settings are stable.
[Category("UniverseExploration")]
public sealed class ProposedUniverseSizeTests
{
    [TestCase("small", 4, 1, 0, TestName = "ProposedSmallUniverse")]
    [TestCase("medium", 8, 2, 1, TestName = "ProposedMediumUniverse")]
    [TestCase("large", 12, 3, 2, TestName = "ProposedLargeUniverse")]
    public void ProposedSizesStayWithinCameraLimitsAcrossSeedsAndLayouts(string name, int small, int medium, int large)
    {
        var repository = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../.."));
        var source = UniverseTestData.ReadPreset(name);
        var parsed = YamlParser.ParseToken(source, "proposed-universe-size-tests");
        Assert.That(parsed.IsSuccess, Is.True);
        var original = (JObject)parsed.Value!;
        var artifacts = Path.Combine(repository, "artifacts/universe");
        Directory.CreateDirectory(artifacts);
        var path = Path.Combine(artifacts, "proposed-" + name + ".csv");
        using var report = new StreamWriter(path, false, new UTF8Encoding(false));
        report.WriteLine("universe,layout,seed,large_planets_enabled,systems,bodies,width,height,max_coordinate,minimum_camera_clearance,min_core_gap_41,large_planets,identity");
        var generated = 0;
        var largestCoordinate = 0f;
        var largePlanetsExercised = 0;
        foreach (var layout in new[] { "disk", "gaussian", "spiral", "ring" })
        foreach (var seed in new long[] { 1, 2, 3, 7, 42, 12345, -8, 999999 })
        for (var allowLarge = 0; allowLarge < (large == 0 ? 1 : 2); allowLarge++)
        {
            var document = (JObject)original.DeepClone();
            document["Layout"] = layout;
            document["Seed"] = seed;
            if (allowLarge == 0 && large > 0) document["Sizes"] = new JArray("small", "medium");
            var preset = UniversePreset.Parse(document.ToString(Formatting.None));
            var manifest = UniverseGenerator.Generate(preset);
            var context = $"{name}, {layout}, seed {seed}, large planets enabled {allowLarge == 1}";
            Assert.That(manifest.Systems, Has.Length.EqualTo(small + medium + large), context);
            var systemCounts = new int[3];
            var planetCounts = new int[manifest.Systems.Length];
            var requiredPlanets = new bool[manifest.Systems.Length];
            var moonCounts = new int[manifest.Bodies.Length];
            var maxCoordinate = 0f;
            var cameraClearance = double.PositiveInfinity;
            var largePlanetCount = 0;
            foreach (var body in manifest.Bodies)
            {
                Assert.That(body.Position.IsFinite(), Is.True, context);
                maxCoordinate = Math.Max(maxCoordinate, Math.Max(body.Position.X, body.Position.Y));
                // Default Camera2D limits; reserve half a 1280x720 viewport at zoom 1.
                cameraClearance = Math.Min(cameraClearance, Math.Min(9_999_360d - body.Position.X, 9_999_640d - body.Position.Y));
                if (body.Role == UniverseBodyRole.Sun)
                {
                    var size = Array.IndexOf(new[] { 1448f, 1773.5f, 2048f }, body.Radius);
                    Assert.That(size, Is.InRange(0, 2), context);
                    systemCounts[size]++;
                }
                else if (body.Role == UniverseBodyRole.Planet)
                {
                    planetCounts[body.SystemId]++;
                    if (preset.Celestials[body.CelestialIndex].GameType == preset.RequiredPlanetGameTypes[1]) requiredPlanets[body.SystemId] = true;
                }
                else moonCounts[body.ParentId]++;
            }
            Assert.That(systemCounts, Is.EqualTo(new[] { small, medium, large }), context);
            foreach (var count in planetCounts) Assert.That(count, Is.InRange(5, 7), context);
            foreach (var system in manifest.Systems)
                if (manifest.Bodies[system.SunId].Radius == 1773.5f)
                    Assert.That(requiredPlanets[system.Id], Is.True, "Every medium system retains its required planet: " + context);
            Assert.That(manifest.SpawnBodyId, Is.InRange(0, manifest.Bodies.Length - 1), context);
            Assert.That(manifest.Bodies[manifest.SpawnBodyId].Role, Is.EqualTo(UniverseBodyRole.Planet), context);
            Assert.That(manifest.SpawnPosition, Is.EqualTo(manifest.Bodies[manifest.SpawnBodyId].Position), context);
            foreach (var body in manifest.Bodies)
            {
                if (body.Role != UniverseBodyRole.Planet) continue;
                if (body.Radius == 1024) Assert.That(moonCounts[body.Id], Is.InRange(1, 2), context);
                else if (body.Radius == 1211.5f) Assert.That(moonCounts[body.Id], Is.InRange(2, 3), context);
                else
                {
                    Assert.That(body.Radius, Is.EqualTo(1373.5f), context);
                    Assert.That(allowLarge, Is.EqualTo(1), context);
                    Assert.That(moonCounts[body.Id], Is.InRange(1, 3), context);
                    largePlanetCount++;
                }
            }
            var minimumGap = double.PositiveInfinity;
            for (var i = 0; i < manifest.Bodies.Length; i++)
            for (var j = 0; j < i; j++)
            {
                var first = manifest.Bodies[i];
                var second = manifest.Bodies[j];
                var dx = (double)first.Position.X - second.Position.X;
                var dy = (double)first.Position.Y - second.Position.Y;
                minimumGap = Math.Min(minimumGap, 0.41 * Math.Sqrt(dx * dx + dy * dy) - first.Radius - second.Radius);
            }
            Assert.That(manifest.Bounds.IsFinite(), Is.True, context);
            Assert.That(manifest.Bounds.X, Is.LessThan(10_000_000), context);
            Assert.That(manifest.Bounds.Y, Is.LessThan(10_000_000), context);
            Assert.That(cameraClearance, Is.GreaterThan(0), context);
            Assert.That(minimumGap, Is.GreaterThan(0), context);
            report.WriteLine(FormattableString.Invariant($"{name},{layout},{seed},{allowLarge == 1},{manifest.Systems.Length},{manifest.Bodies.Length},{manifest.Bounds.X:F3},{manifest.Bounds.Y:F3},{maxCoordinate:F3},{cameraClearance:F3},{minimumGap:F6},{largePlanetCount},{manifest.Identity}"));
            largestCoordinate = Math.Max(largestCoordinate, maxCoordinate);
            largePlanetsExercised += largePlanetCount;
            generated++;
        }
        if (large > 0) Assert.That(largePlanetsExercised, Is.GreaterThan(0));
        report.Flush();
        TestContext.Progress.WriteLine(FormattableString.Invariant($"{name}: {generated} universes; largest body coordinate {largestCoordinate:F3}; large planets exercised {largePlanetsExercised}."));
        TestContext.AddTestAttachment(path);
    }
}
