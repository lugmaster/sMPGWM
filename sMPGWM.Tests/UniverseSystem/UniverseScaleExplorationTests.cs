using System.Diagnostics;
using System.Text;
using Godot;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.UniverseSystem;

// TEMPORARY-TEST: UNIVERSE-SCALE-EXPLORATION-001
// Remove once universe size and parallax settings are stable.
[Category("UniverseExploration")]
public sealed class UniverseScaleExplorationTests
{
    [Test]
    public void ApplicationPresetCapsAreDistinctFromCoordinatePrecisionLimits()
    {
        var source = UniverseTestData.ReadPreset();
        var parsed = YamlParser.ParseToken(source, "universe-scale-exploration-caps");
        Assert.That(parsed.IsSuccess, Is.True);
        var document = (JObject)parsed.Value!;
        document["required_planets"] = new JObject();
        document["sizes"] = new JArray("large");
        document["systems"] = new JObject
        {
            ["small"] = new JArray(0, 0), ["medium"] = new JArray(0, 0), ["large"] = new JArray(100, 100)
        };
        document["planets"] = new JArray(9, 9);
        document["moons"]!["large"] = new JArray(3, 3);
        Assert.DoesNotThrow(() => UniversePreset.Parse(document.ToString()));
        document["systems"]!["large"] = new JArray(101, 101);
        Assert.Throws<ArgumentException>(() => UniversePreset.Parse(document.ToString()));
        document["systems"]!["large"] = new JArray(100, 100);
        document["planets"] = new JArray(10, 10);
        var aboveBodyBudget = Assert.Throws<ArgumentException>(() => UniversePreset.Parse(document.ToString()));
        Assert.That(aboveBodyBudget!.Message, Does.Contain("body budget"));

        document["systems"]!["large"] = new JArray(64, 64);
        document["planets"] = new JArray(7, 7);
        document["moons"]!["large"] = new JArray(8, 8);
        var atBudget = UniversePreset.Parse(document.ToString());
        Assert.That(atBudget.Systems[2][1] * (1 + atBudget.Planets[1] * (1 + atBudget.Moons[2][1])),
            Is.EqualTo(UniversePreset.MaximumBodies));
        document["systems"]!["large"] = new JArray(65, 65);
        Assert.Throws<ArgumentException>(() => UniversePreset.Parse(document.ToString()));
        TestContext.Progress.WriteLine("Application caps: 100 systems and a 4096-body worst-case budget accepted; 101 systems and 4100 bodies rejected before generation.");
    }

    [Test]
    public void SeedsSystemCountsAndLargeBodiesReportOverlapAndCoordinatePrecision()
    {
        var repository = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../.."));
        var source = UniverseTestData.ReadPreset();
        var parsed = YamlParser.ParseToken(source, "universe-scale-exploration");
        Assert.That(parsed.IsSuccess, Is.True);
        var original = (JObject)parsed.Value!;
        var artifacts = Path.Combine(repository, "artifacts/universe");
        var presets = Path.Combine(artifacts, "exploration-presets");
        Directory.CreateDirectory(presets);
        var reportPath = Path.Combine(artifacts, "scale-exploration.csv");
        using var report = new StreamWriter(reportPath, false, new UTF8Encoding(false));
        report.WriteLine("scenario,layout,seed,systems,bodies,width,height,max_coordinate,max_float_ulp,core_threshold_percent,limiting_first,limiting_second,min_canonical_gap,min_gap_40,min_gap_41,min_gap_45,min_gap_60,overlap_pairs_40,overlap_pairs_41,overlap_pairs_45,overlap_pairs_60,projection_error_40,projection_error_41,projection_error_60,generation_ms,identity");

        var scenarios = new (string Name, int Small, int Medium, int Large, int Planets, int Moons, bool AllLarge)[]
        {
            ("small_current", 4, 1, 0, 0, 0, false),
            ("medium_mixed", 6, 3, 1, 0, 0, false),
            ("large_mixed", 12, 6, 2, 0, 0, false),
            ("fifty_mixed", 30, 15, 5, 0, 0, false),
            ("hundred_mixed", 60, 30, 10, 0, 0, false),
            ("five_large", 0, 0, 5, 0, 0, true),
            ("dense_large", 0, 0, 12, 30, 10, true),
            ("hundred_large", 0, 0, 100, 9, 3, true),
            ("hundred_large_no_moons", 0, 0, 100, 30, 0, true)
        };
        var seeds = new long[] { 1, 2, 3, 7, 42, 12345, -8, 999999 };
        var generated = 0;
        foreach (var scenario in scenarios)
        {
            var layouts = scenario.Name == "dense_large" ? new[] { "disk", "gaussian", "spiral", "ring" } : new[] { "disk" };
            foreach (var layout in layouts)
            foreach (var seed in seeds)
            {
                var document = (JObject)original.DeepClone();
                document["seed"] = seed;
                if (scenario.Name != "small_current")
                {
                    document["name"] = scenario.Name;
                    document["layout"] = layout;
                    document["systems"] = new JObject
                    {
                        ["small"] = new JArray(scenario.Small, scenario.Small),
                        ["medium"] = new JArray(scenario.Medium, scenario.Medium),
                        ["large"] = new JArray(scenario.Large, scenario.Large)
                    };
                    document["sizes"] = scenario.AllLarge ? new JArray("large") : new JArray("small", "medium", "large");
                    document["moons"]!["large"] = new JArray(2, 3);
                    if (scenario.Medium == 0) document["required_planets"] = new JObject();
                    if (scenario.Planets > 0)
                    {
                        document["planets"] = new JArray(scenario.Planets, scenario.Planets);
                        foreach (var name in new[] { "small", "medium", "large" })
                            document["moons"]![name] = new JArray(scenario.Moons, scenario.Moons);
                    }
                }
                var json = document.ToString(Formatting.Indented);
                var preset = UniversePreset.Parse(json);
                var stopwatch = Stopwatch.StartNew();
                var manifest = UniverseGenerator.Generate(preset);
                stopwatch.Stop();
                var elapsed = stopwatch.Elapsed.TotalMilliseconds;
                Assert.That(manifest.Bounds.IsFinite(), Is.True);
                Assert.That(manifest.SpawnPosition.IsFinite(), Is.True);
                Assert.That(manifest.Bodies.Length, Is.LessThanOrEqualTo(UniversePreset.MaximumBodies));
                if (seed == seeds[0])
                {
                    var repeated = UniverseGenerator.Generate(UniversePreset.Parse(json));
                    Assert.That(repeated, Is.Not.Null);
                    Assert.That(repeated.Identity, Is.EqualTo(manifest.Identity));
                    Assert.That(repeated.Bounds, Is.EqualTo(manifest.Bounds));
                    Assert.That(repeated.Bodies, Is.EqualTo(manifest.Bodies));
                    Assert.That(repeated.Systems, Is.EqualTo(manifest.Systems));
                }
                var bodies = manifest.Bodies;
                var maxCoordinate = 0f;
                var maxUlp = 0f;
                var projectionErrors = new double[3];
                var factors = new[] { .4f, .41f, .6f };
                foreach (var body in bodies)
                {
                    Assert.That(body.Position.IsFinite(), Is.True);
                    maxCoordinate = Math.Max(maxCoordinate, Math.Max(Math.Abs(body.Position.X), Math.Abs(body.Position.Y)));
                    maxUlp = Math.Max(maxUlp, Math.Max(MathF.BitIncrement(body.Position.X) - body.Position.X,
                        MathF.BitIncrement(body.Position.Y) - body.Position.Y));
                    if (scenario.AllLarge)
                    {
                        var expected = body.Role switch
                        {
                            UniverseBodyRole.Sun => 2048f,
                            UniverseBodyRole.Planet => 1373.5f,
                            _ => 374.5f
                        };
                        Assert.That(body.CoreRadius, Is.EqualTo(expected));
                    }
                    var camera = body.Position + new Vector2(1024.25f, -512.25f);
                    for (var f = 0; f < factors.Length; f++)
                    {
                        var actual = body.Position * factors[f] - camera * factors[f];
                        var expectedX = ((double)body.Position.X - camera.X) * factors[f];
                        var expectedY = ((double)body.Position.Y - camera.Y) * factors[f];
                        projectionErrors[f] = Math.Max(projectionErrors[f], Math.Max(Math.Abs(actual.X - expectedX), Math.Abs(actual.Y - expectedY)));
                    }
                }
                var threshold = 0d;
                var firstId = -1;
                var secondId = -1;
                var canonicalGap = double.PositiveInfinity;
                var minimumGaps = new[] { double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity };
                var overlapCounts = new int[4];
                var overlapFactors = new[] { .4d, .41d, .45d, .6d };
                for (var i = 0; i < bodies.Length; i++)
                for (var j = 0; j < i; j++)
                {
                    var dx = (double)bodies[i].Position.X - bodies[j].Position.X;
                    var dy = (double)bodies[i].Position.Y - bodies[j].Position.Y;
                    var distance = Math.Sqrt(dx * dx + dy * dy);
                    var radius = (double)bodies[i].CoreRadius + bodies[j].CoreRadius;
                    var currentThreshold = radius / distance;
                    if (currentThreshold > threshold)
                    {
                        threshold = currentThreshold;
                        firstId = i;
                        secondId = j;
                    }
                    canonicalGap = Math.Min(canonicalGap, distance - radius);
                    for (var f = 0; f < overlapFactors.Length; f++)
                    {
                        var gap = distance * overlapFactors[f] - radius;
                        minimumGaps[f] = Math.Min(minimumGaps[f], gap);
                        if (gap < 0) overlapCounts[f]++;
                    }
                }
                var filename = scenario.Name + (layout == "disk" ? "" : "_" + layout) + "-" + seed + ".json";
                File.WriteAllText(Path.Combine(presets, filename), json);
                report.WriteLine(FormattableString.Invariant($"{scenario.Name},{layout},{seed},{manifest.Systems.Length},{bodies.Length},{manifest.Bounds.X:F3},{manifest.Bounds.Y:F3},{maxCoordinate:F3},{maxUlp:F6},{threshold * 100:F9},{firstId},{secondId},{canonicalGap:F6},{minimumGaps[0]:F6},{minimumGaps[1]:F6},{minimumGaps[2]:F6},{minimumGaps[3]:F6},{overlapCounts[0]},{overlapCounts[1]},{overlapCounts[2]},{overlapCounts[3]},{projectionErrors[0]:F6},{projectionErrors[1]:F6},{projectionErrors[2]:F6},{elapsed:F3},{manifest.Identity}"));
                report.Flush();
                Assert.That(canonicalGap, Is.GreaterThan(0), $"Canonical bodies overlap in {filename}.");
                generated++;
            }
            TestContext.Progress.WriteLine($"Completed {scenario.Name}: {seeds.Length * layouts.Length} universes.");
        }
        TestContext.Progress.WriteLine($"Explored {generated} universes. CSV: {reportPath}");
        TestContext.AddTestAttachment(reportPath, "Temporary universe scale and seed exploration");
    }
}
