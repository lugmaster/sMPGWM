using System.Diagnostics;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests;

[Explicit("Run manually to measure asteroid generation stages.")]
public sealed class AsteroidPlacementTimingTests
{
    [Test]
    public async Task MeasureConfiguredLargeUniverse()
    {
        for (var run = 0; run < 1; run++)
        {
            var timer = Stopwatch.StartNew();
            var catalogue = AsteroidCatalogueLoader.Load(source => GameplayTestData.Read(
                source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName), _ => new Vector2I(4096, 4096));
            var catalogueMs = timer.Elapsed.TotalMilliseconds;
            var universe = UniverseGenerator.Generate(UniversePreset.Parse(UniverseSystem.UniverseTestData.ReadPreset("large"))) with { ParallaxFactor = 0.6f };
            var stages = new Dictionary<string, double>();
            var previous = "setup";
            var stamp = Stopwatch.GetTimestamp();
            var yields = 0;
            void Status(string stage, string detail)
            {
                var now = Stopwatch.GetTimestamp();
                stages.TryGetValue(previous, out var elapsed);
                stages[previous] = elapsed + Stopwatch.GetElapsedTime(stamp, now).TotalMilliseconds;
                previous = stage;
                stamp = now;
            }
            var total = Stopwatch.StartNew();
            var layout = await AsteroidFieldGenerator.GenerateUniverseAsync(catalogue, universe,
                Array.Empty<AsteroidFieldExclusion>(), 268435456,
                () => { yields++; return Task.CompletedTask; }, status: Status);
            Status("done", "");
            TestContext.Out.WriteLine(System.Text.Json.JsonSerializer.Serialize(new {
                run, catalogueMs, totalMs = total.Elapsed.TotalMilliseconds,
                fields = layout.Fields.Count, asteroids = layout.Instances.Count, yields, stages }));
            Assert.That(layout.Instances.Count, Is.GreaterThan(0));
        }
    }
}

