using sMPGWM.Tests.Support;
using System.Reflection;
using System.Xml.Linq;

namespace sMPGWM.Tests;

[Parallelizable(ParallelScope.Children)]
public class GodotIntegrationTests
{
    [TestCaseSource(nameof(HeadlessGroups))]
    public Task Headless(string group, string fixtures) => RunInsideGodot(group, fixtures);

    private static IEnumerable<TestCaseData> HeadlessGroups()
    {
        var selection = Environment.GetEnvironmentVariable("SMPGWM_GODOT_FIXTURES");
        if (!string.IsNullOrWhiteSpace(selection))
        {
            yield return new TestCaseData("selected", selection).SetName("Headless(selected)");
            yield break;
        }

        // Each group gets its own project and user directory so native state cannot leak across groups.
        var groups = new[] { new List<string>(), new List<string>(), new List<string>(), new List<string>() };
        foreach (var type in typeof(GodotTestRunner).Assembly.GetTypes())
        {
            var godot = false;
            foreach (var category in type.GetCustomAttributes<CategoryAttribute>(true)) godot |= category.Name == "Godot";
            if (!godot)
                foreach (var method in type.GetMethods())
                    foreach (var category in method.GetCustomAttributes<CategoryAttribute>(true)) godot |= category.Name == "Godot";
            if (!godot || type.FullName == null) continue;
            var group = type.FullName.StartsWith("sMPGWM.Tests.UiSystem.Station", StringComparison.Ordinal) ? 3 :
                type.FullName.StartsWith("sMPGWM.Tests.UiSystem.", StringComparison.Ordinal) ? 2 :
                type.FullName.StartsWith("sMPGWM.Tests.NetworkSystem.", StringComparison.Ordinal) ? 1 : 0;
            groups[group].Add(type.FullName);
        }
        groups[0].Add(typeof(CelestialAreaSimulationTests).FullName!);
        groups[0].Add(typeof(MovementSystem.ShipTeleportPhysicsTests).FullName!);
        var names = new[] { "gameplay", "network", "ui", "station-ui" };
        for (var index = 0; index < groups.Length; index++)
        {
            groups[index].Sort(StringComparer.Ordinal);
            yield return new TestCaseData(names[index], string.Join(';', groups[index])).SetName($"Headless({names[index]})");
        }
    }

    [TestCase("station")]
    [TestCase("shield")]
    [TestCase("thruster")]
    [TestCase("drone")]
    [TestCase("kit")]
    [TestCase("loot")]
    [TestCase("tracer")]
    [TestCase("mining")]
    [TestCase("orb")]
    [TestCase("target")]
    [TestCase("asteroid")]
    [TestCase("crafting")]
    [Category("Graphics")]
    public Task Rendering(string scene) => RunInsideGodot(scene);

    [Test, Explicit("Measure rendered combat and host encoding in an isolated process.")]
    public Task CombatProfile() => RunInsideGodot("combat-profile");

    [Test, Explicit("Start a local LAN host and measure rendered repair drones and the Abilities bus.")]
    public Task DroneHost() => RunInsideGodot("drone-host");

    private static async Task RunInsideGodot(string group, string? fixtures = null)
    {
        using var project = new GodotProject();
        var staging = project.Root;
        project.StageIntegration();
        if (group is "gameplay" or "selected") GameplayTestData.StageGameplayFixtures(staging);
        if (group == "loot") LootRenderingTests.Stage(staging);
        var report = Path.Combine(staging, "results.xml");
        var wasapi = group == "combat-profile" && CombatPresentationProfile.UseWasapi;
        if (wasapi && !OperatingSystem.IsWindows()) Assert.Fail("The WASAPI output check requires Windows.");
        var start = fixtures == null
            ? project.StartInfo("--position", "-32000,-32000", "--resolution", "1024x768", "--audio-driver", wasapi ? "WASAPI" : "Dummy")
            : project.StartInfo("--headless");
        if (group is "combat-profile" or "drone-host")
        {
            if (group == "combat-profile" && Environment.GetEnvironmentVariable("SMPGWM_COMBAT_NO_VSYNC") == "1")
                start.ArgumentList.Add("--disable-vsync");
            start.ArgumentList.Add("--rendering-method");
            start.ArgumentList.Add("forward_plus");
            if (OperatingSystem.IsWindows())
            {
                start.ArgumentList.Add("--rendering-driver");
                start.ArgumentList.Add("d3d12");
            }
        }
        start.ArgumentList.Add("--");
        start.ArgumentList.Add(typeof(GodotTestRunner).Assembly.Location);
        start.ArgumentList.Add(report);
        if (fixtures != null) start.Environment["SMPGWM_GODOT_FIXTURES"] = fixtures;
        else start.Environment["SMPGWM_RENDER_SCENE"] = group;

        string LastTest() => File.Exists(report + ".progress") ? File.ReadAllText(report + ".progress") : "No test case started.";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        try
        {
            var (exitCode, output) = await GodotProject.Run(start, timeout.Token);
            Assert.That(File.Exists(report), Is.True, $"Godot exited {exitCode}. Last started: {LastTest()}\n{output}");
            var results = XDocument.Load(report);
            var failures = new System.Text.StringBuilder();
            foreach (var test in results.Descendants("test-case"))
            {
                if ((string?)test.Attribute("result") != "Passed") failures.AppendLine(test.ToString());
                else if (test.Element("output") is { } log) TestContext.Progress.Write(log.Value);
            }
            Assert.That(exitCode, Is.Zero, $"{failures}\n{output}");
            if (results.Root!.Element("measurements") is { } measurements)
                TestContext.Progress.WriteLine(measurements.Value);
            TestContext.Progress.WriteLine($"Godot {group} passed {results.Root!.Attribute("passed")?.Value} tests.");
        }
        catch (OperationCanceledException)
        {
            Assert.Fail("Godot integration test timed out. Last started: " + LastTest());
        }
    }
}
