using System.Text;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.UniverseSystem;

// TEMPORARY-TEST: CELESTIAL-OVERLAP-EXPLORATION-001
// Remove once universe size and parallax settings are stable.
[Category("UniverseExploration")]
public sealed class CelestialOverlapTests
{
    [Test]
    public void CurrentPresetOverlapSweepReportsAllPercentagesWithoutChangingGeometry()
    {
        var repository = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../.."));
        var preset = UniversePreset.Parse(UniverseTestData.ReadPreset());
        var manifest = UniverseGenerator.Generate(preset);
        var bodies = manifest.Bodies;
        var originalBodies = (UniverseBody[])bodies.Clone();
        var pairCount = bodies.Length * (bodies.Length - 1) / 2;
        var pairs = new (int First, int Second, double Distance, double Core, double Radius, double Square)[pairCount];
        var next = 0;
        for (var i = 0; i < bodies.Length; i++)
        for (var j = 0; j < i; j++)
        {
            var dx = Math.Abs((double)bodies[i].Position.X - bodies[j].Position.X);
            var dy = Math.Abs((double)bodies[i].Position.Y - bodies[j].Position.Y);
            var distance = Math.Sqrt(dx * dx + dy * dy);
            Assert.That(distance, Is.GreaterThan(0));
            var core = (double)bodies[i].Radius + bodies[j].Radius;
            var radius = (double)bodies[i].Radius + bodies[j].Radius;
            pairs[next++] = (i, j, distance, core / distance, radius / distance, radius / Math.Max(dx, dy));
        }

        var report = new StringBuilder("percent,core_circle_pairs,radius_circle_pairs,sprite_square_pairs,minimum_core_gap,minimum_radius_gap\n");
        var previousCoreCount = pairCount;
        var previousRadiusCount = pairCount;
        var previousSquareCount = pairCount;
        var firstClearCore = 0;
        var firstClearRadius = 0;
        var firstClearSquare = 0;
        for (var percent = 1; percent <= 100; percent++)
        {
            var factor = percent / 100d;
            var coreCount = 0;
            var radiusCount = 0;
            var squareCount = 0;
            var coreGap = double.PositiveInfinity;
            var radiusGap = double.PositiveInfinity;
            foreach (var pair in pairs)
            {
                var first = bodies[pair.First];
                var second = bodies[pair.Second];
                var projectedDistance = factor * pair.Distance;
                var currentCoreGap = projectedDistance - first.Radius - second.Radius;
                var currentRadiusGap = projectedDistance - first.Radius - second.Radius;
                if (currentCoreGap < 0) coreCount++;
                if (currentRadiusGap < 0) radiusCount++;
                if (factor < pair.Square) squareCount++;
                coreGap = Math.Min(coreGap, currentCoreGap);
                radiusGap = Math.Min(radiusGap, currentRadiusGap);
            }
            Assert.That(coreCount, Is.LessThanOrEqualTo(previousCoreCount));
            Assert.That(radiusCount, Is.LessThanOrEqualTo(previousRadiusCount));
            Assert.That(squareCount, Is.LessThanOrEqualTo(previousSquareCount));
            Assert.That(coreCount, Is.LessThanOrEqualTo(radiusCount));
            Assert.That(radiusCount, Is.LessThanOrEqualTo(squareCount));
            previousCoreCount = coreCount;
            previousRadiusCount = radiusCount;
            previousSquareCount = squareCount;
            if (coreCount == 0 && firstClearCore == 0) firstClearCore = percent;
            if (radiusCount == 0 && firstClearRadius == 0) firstClearRadius = percent;
            if (squareCount == 0 && firstClearSquare == 0) firstClearSquare = percent;
            report.AppendLine(FormattableString.Invariant($"{percent},{coreCount},{radiusCount},{squareCount},{coreGap:F6},{radiusGap:F6}"));
        }
        Assert.That(firstClearCore, Is.InRange(1, 100));
        Assert.That(bodies, Is.EqualTo(originalBodies));
        TestContext.Progress.WriteLine($"Preset {preset.Name}; identity {manifest.Identity}; {bodies.Length} bodies; {pairCount} pairs.");
        TestContext.Progress.WriteLine($"First clear integer percentage: core circles={firstClearCore}, radius circles={firstClearRadius}, sprite squares={firstClearSquare} (0 means none within 1..100).");

        Array.Sort(pairs, (a, b) => b.Core.CompareTo(a.Core));
        var details = new StringBuilder("first_id,second_id,first_role,second_role,first_scene,second_scene,same_system,distance,core_threshold_percent,radius_threshold_percent,square_threshold_percent\n");
        foreach (var pair in pairs)
        {
            var first = bodies[pair.First];
            var second = bodies[pair.Second];
            details.AppendLine(FormattableString.Invariant($"{first.Id},{second.Id},{first.Role},{second.Role},{manifest.Celestials[first.CelestialIndex].SceneType},{manifest.Celestials[second.CelestialIndex].SceneType},{first.SystemId == second.SystemId},{pair.Distance:F6},{pair.Core * 100:F6},{pair.Radius * 100:F6},{pair.Square * 100:F6}"));
        }
        var limiting = pairs[0];
        TestContext.Progress.WriteLine(FormattableString.Invariant($"Largest core-circle threshold: {limiting.Core * 100:F6}% for bodies {limiting.First} and {limiting.Second}."));
        var artifacts = Path.Combine(repository, "artifacts/universe");
        Directory.CreateDirectory(artifacts);
        foreach (var (name, content) in new[] { ("celestial-overlap-sweep.csv", report), ("celestial-overlap-pairs.csv", details) })
        {
            var path = Path.Combine(artifacts, name);
            File.WriteAllText(path, content.ToString());
            TestContext.AddTestAttachment(path);
        }
    }
}
