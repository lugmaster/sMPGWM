using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.UniverseSystem;

// TEMPORARY-TEST: UNIVERSE-CAMERA-BORDER-EXPLORATION-001
// Remove once universe size and parallax settings are stable.
[Category("UniverseExploration")]
public sealed class UniverseCameraBorderExplorationTests
{
    [Test]
    public void CurrentDensityAndDenseLargeSystemsLocateTheCameraBorder()
    {
        var repository = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../.."));
        var source = UniverseTestData.ReadPreset();
        var parsed = YamlParser.ParseToken(source, "universe-camera-border-exploration");
        Assert.That(parsed.IsSuccess, Is.True);
        var original = (JObject)parsed.Value!;
        var artifacts = Path.Combine(repository, "artifacts/universe");
        Directory.CreateDirectory(artifacts);
        var path = Path.Combine(artifacts, "camera-border-exploration.csv");
        using var report = new StreamWriter(path, false, new UTF8Encoding(false));
        report.WriteLine("scenario,seed,small,medium,large,bodies,width,height,longest_side,max_coordinate,outside_camera,beyond_ten_million,identity");
        var scenarios = new List<(string Name, int Small, int Medium, int Large, bool AllLarge, bool Dense)>
        {
            ("requested_current_density", 5, 3, 1, false, false),
            ("hundred_large_current_density", 0, 0, 100, false, false),
            ("hundred_small_current_density", 100, 0, 0, false, false),
            ("hundred_medium_current_density", 0, 100, 0, false, false),
            ("hundred_large_large_planets", 0, 0, 100, true, false)
        };
        for (var count = 1; count <= 12; count++)
            scenarios.Add(("dense_large_" + count, 0, 0, count, true, true));
        var generated = 0;
        foreach (var scenario in scenarios)
        foreach (var seed in new long[] { 1, 2, 3, 7, 42, 12345, -8, 999999 })
        {
            var document = (JObject)original.DeepClone();
            document["seed"] = seed;
            document["layout"] = "disk";
            document["systems"] = new JObject
            {
                ["small"] = new JArray(scenario.Small, scenario.Small),
                ["medium"] = new JArray(scenario.Medium, scenario.Medium),
                ["large"] = new JArray(scenario.Large, scenario.Large)
            };
            if (scenario.Medium == 0) document["required_planets"] = new JObject();
            if (scenario.AllLarge)
            {
                document["sizes"] = new JArray("large");
                document["moons"]!["large"] = scenario.Dense ? new JArray(10, 10) : new JArray(2, 3);
            }
            if (scenario.Dense) document["planets"] = new JArray(30, 30);
            var manifest = UniverseGenerator.Generate(UniversePreset.Parse(document.ToString(Formatting.None)));
            Assert.That(manifest.Bounds.IsFinite(), Is.True);
            Assert.That(manifest.Bodies.Length, Is.LessThanOrEqualTo(UniversePreset.MaximumBodies));
            var maxCoordinate = 0f;
            var outside = 0;
            var beyond = 0;
            foreach (var body in manifest.Bodies)
            {
                Assert.That(body.Position.IsFinite(), Is.True);
                maxCoordinate = Math.Max(maxCoordinate, Math.Max(body.Position.X, body.Position.Y));
                if (body.Position.X > 9_999_360 || body.Position.Y > 9_999_640) outside++;
                if (body.Position.X > 10_000_000 || body.Position.Y > 10_000_000) beyond++;
            }
            report.WriteLine(FormattableString.Invariant($"{scenario.Name},{seed},{scenario.Small},{scenario.Medium},{scenario.Large},{manifest.Bodies.Length},{manifest.Bounds.X:F3},{manifest.Bounds.Y:F3},{Math.Max(manifest.Bounds.X, manifest.Bounds.Y):F3},{maxCoordinate:F3},{outside},{beyond},{manifest.Identity}"));
            generated++;
        }
        report.Flush();
        TestContext.Progress.WriteLine($"Camera border exploration: {generated} universes; 1280x720 viewport at zoom 1 without rotation. {path}");
        TestContext.AddTestAttachment(path);
    }
}
