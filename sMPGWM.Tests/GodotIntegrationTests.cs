using System.Diagnostics;
using System.Reflection;
using System.Xml.Linq;

namespace sMPGWM.Tests;

[TestFixture]
public class GodotIntegrationTests
{
    [Test]
    public async Task RegistryInventoryEquipmentHotbarAndPresentation_RunInsideGodot()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SMPGWM_GODOT_FIXTURES")))
        {
            await RunInsideGodot(false);
            return;
        }
        // Bound native scene/deferred-callback lifetimes independently of the size of the test assembly.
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
            await RunInsideGodot(false, fixtures: string.Join(';', groups[index]), group: names[index]);
        }
    }

    [Test]
    [Category("Graphics")]
    public Task PooledStationRendersAfterPhysicsActivationAndCacheReentry() => RunInsideGodot(true);

    [Test]
    [Category("Graphics")]
    public Task AsteroidFieldsPublishAtomicallyAndPreserveRenderingOnReuse() => RunInsideGodot(false, true);

    [Test]
    [Category("Graphics")]
    public Task CraftingMenuAndCollectionFitRenderedWindow() => RunInsideGodot(false, craftingRendering: true);

    private static async Task RunInsideGodot(bool stationRendering, bool asteroidRendering = false, bool craftingRendering = false,
        string? fixtures = null, string? group = null)
    {
        var root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../.."));
        var game = Path.Combine(root, "sMPGWM.Game");
        var configuration = new DirectoryInfo(TestContext.CurrentContext.TestDirectory).Parent!.Name;
        var staging = Path.Combine(Path.GetTempPath(), "sMPGWM-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            // Copy only what these integration tests use. The actual game configuration and user data stay untouched.
            CopyTree(Path.Combine(game, ".godot/mono/temp/bin", configuration), Path.Combine(staging, ".godot/mono/temp/bin/Debug"));
            CopyTree(Path.Combine(game, "addons/godot_advanced_logger"), Path.Combine(staging, "addons/godot_advanced_logger"));
            CopyTree(Path.Combine(game, "Scripts"), Path.Combine(staging, "Scripts"));
            CopyTree(Path.Combine(game, "assets/ui/cursors"), Path.Combine(staging, "assets/ui/cursors"));
            CopyTree(Path.Combine(game, "assets/loadingscreen"), Path.Combine(staging, "assets/loadingscreen"));
            CopyTree(Path.Combine(game, "assets/game_data"), Path.Combine(staging, "assets/game_data"));
            if (group == "gameplay" || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SMPGWM_GODOT_FIXTURES")))
                GameplayTestData.StageSupportFighter(staging);
            CopyTree(Path.Combine(game, "assets/ui/icons/atlases"), Path.Combine(staging, "assets/ui/icons/atlases"));
            Copy(Path.Combine(game, "scenes/game/game_objects/ship.tscn"), Path.Combine(staging, "scenes/game/game_objects/ship.tscn"));
            CopyTree(Path.Combine(game, "scenes/ui"), Path.Combine(staging, "scenes/ui"));
            Copy(Path.Combine(game, "config/config.cfg"), Path.Combine(staging, "config/config.cfg"));
            Copy(Path.Combine(game, "scenes/game/ui_canvas.tscn"), Path.Combine(staging, "scenes/game/ui_canvas.tscn"));
            CopyTree(Path.Combine(game, "assets/world"), Path.Combine(staging, "assets/world"));
            CopyTree(Path.Combine(game, "scenes/vfx"), Path.Combine(staging, "scenes/vfx"));
            CopyTree(Path.Combine(game, "assets/vfx"), Path.Combine(staging, "assets/vfx"));
            CopyTree(Path.Combine(game, "assets/shaders"), Path.Combine(staging, "assets/shaders"));
            CopyTree(Path.Combine(game, "assets/audio/sound_effects"), Path.Combine(staging, "assets/audio/sound_effects"));
            CopyTree(Path.Combine(game, ".godot/imported"), Path.Combine(staging, ".godot/imported"));
            CopyTree(Path.Combine(game, "assets/mocks"), Path.Combine(staging, "assets/mocks"));
            File.WriteAllText(Path.Combine(staging, "project.godot"), """
                config_version=5
                [application]
                config/name="sMPGWM integration tests"
                run/main_scene="res://tests.tscn"
                [autoload]
                LogManager="*res://addons/godot_advanced_logger/core/LogManager.cs"
                ConfigLoader="*res://Scripts/GameConfigSystem/ConfigLoader.cs"
                IconDefinitions="*res://Scripts/UtilitySystem/UiComponents/IconDefinitions.cs"
                ModalController="*res://Scripts/UtilitySystem/UiComponents/ModalController.cs"
                DefinitionStartup="*res://Scripts/GameplayDataSystem/DefinitionStartup.cs"
                [dotnet]
                project/assembly_name="sMPGWM"
                [rendering]
                renderer/rendering_method="gl_compatibility"
                """);
            File.WriteAllText(Path.Combine(staging, "tests.tscn"), """
                [gd_scene load_steps=2 format=3]
                [ext_resource type="Script" path="res://Scripts/UtilitySystem/Mocks/HeadlessTestHost.cs" id="1"]
                [node name="Tests" type="Node"]
                script = ExtResource("1")
                """);
            var report = Path.Combine(staging, "results.xml");
            var start = new ProcessStartInfo(FindGodot())
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = staging
            };
            if (stationRendering || asteroidRendering || craftingRendering)
                foreach (var argument in new[] { "--position", "-32000,-32000", "--resolution", "1024x768", "--audio-driver", "Dummy" })
                    start.ArgumentList.Add(argument);
            else start.ArgumentList.Add("--headless");
            foreach (var argument in new[] { "--path", staging, "--", typeof(GodotTestRunner).Assembly.Location, report })
                start.ArgumentList.Add(argument);
            start.Environment["APPDATA"] = Path.Combine(staging, "userdata");
            start.Environment["XDG_DATA_HOME"] = Path.Combine(staging, "userdata");
            if (fixtures != null) start.Environment["SMPGWM_GODOT_FIXTURES"] = fixtures;
            start.Environment["SMPGWM_STATION_RENDER"] = stationRendering ? "1" : "0";
            start.Environment["SMPGWM_ASTEROID_RENDER"] = asteroidRendering ? "1" : "0";
            start.Environment["SMPGWM_CRAFTING_RENDER"] = craftingRendering ? "1" : "0";
            if (craftingRendering) start.Environment["SMPGWM_CRAFTING_CAPTURE"] = TestContext.CurrentContext.WorkDirectory;
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                process.Kill(true);
                await process.WaitForExitAsync();
                var progress = File.Exists(report + ".progress") ? File.ReadAllText(report + ".progress") : "No test case started.";
                throw new AssertionException("Godot integration test timed out. Last started: " + progress);
            }
            var output = await stdout + await stderr;
            var diagnostics = output.Length <= 65536 ? output : output[..16384] + "\n[Output truncated]\n" + output[^49152..];
            var lastTest = File.Exists(report + ".progress") ? File.ReadAllText(report + ".progress") : "No test case started.";
            Assert.That(File.Exists(report), Is.True, $"Godot exited {process.ExitCode}. Last started: {lastTest}\n{diagnostics}");
            var results = XDocument.Load(report);
            var destination = Path.Combine(TestContext.CurrentContext.WorkDirectory, craftingRendering ? "crafting-render-results.xml" : asteroidRendering ? "asteroid-render-results.xml" : stationRendering ? "station-render-results.xml" : group != null ? $"godot-{group}-results.xml" : "godot-results.xml");
            File.Copy(report, destination, true);
            TestContext.AddTestAttachment(destination, "Individual Godot test results");
            var failures = results.Descendants("test-case").Where(n => (string?)n.Attribute("result") != "Passed");
            Assert.That(process.ExitCode, Is.Zero, string.Join("\n", failures.Select(n => n.ToString())) + "\n" + diagnostics);
            TestContext.Progress.WriteLine($"Godot: {results.Root!.Attribute("passed")} passed; {results.Root.Attribute("skipped")} skipped.");
        }
        finally
        {
            var resolved = Path.GetFullPath(staging);
            var temporaryRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!resolved.StartsWith(temporaryRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Test cleanup target is outside the temporary directory.");
            Directory.Delete(resolved, true);
        }
    }

    private static string FindGodot()
    {
        var configured = Environment.GetEnvironmentVariable("GODOT_BIN");
        if (!string.IsNullOrWhiteSpace(configured)) return configured;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Path.Combine(home, "godot_engine/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe");
        return File.Exists(local) ? local : "godot";
    }

    private static void Copy(string source, string destination)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Copy(source, destination, true);
    }

    private static void CopyTree(string source, string destination)
    {
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            Copy(file, Path.Combine(destination, Path.GetRelativePath(source, file)));
    }
}
