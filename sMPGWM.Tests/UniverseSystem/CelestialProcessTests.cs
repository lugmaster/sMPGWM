using System.Diagnostics;
using System.Globalization;

namespace sMPGWM.Tests.UniverseSystem;

public sealed class CelestialProcessTests
{
    [TestCase(0.01f)]
    [TestCase(0.4f)]
    [TestCase(0.6f)]
    // TEMPORARY-TEST: CELESTIAL-FACTOR-EXPLORATION-001
    // Remove this extra factor case once universe size and parallax settings are stable.
    [TestCase(0.41f)]
    [TestCase(1f)]
    [Category("Graphics")]
    public async Task ActualPinnedShadersRenderEveryBodyAndKeepFlightCacheBounded(float factor)
    {
        var repository = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../.."));
        var game = Path.Combine(repository, "sMPGWM.Game");
        var configuration = new DirectoryInfo(TestContext.CurrentContext.TestDirectory).Parent!.Name;
        var staging = Path.Combine(Path.GetTempPath(), "sMPGWM-celestial-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            foreach (var directory in new[] { ".godot/mono/temp/bin/" + configuration, "Scripts/UniverseSystem", "addons/godot_advanced_logger", "assets/world/celestial" })
                CopyTree(Path.Combine(game, directory), Path.Combine(staging, directory == ".godot/mono/temp/bin/" + configuration ? ".godot/mono/temp/bin/Debug" : directory));
            Directory.CreateDirectory(Path.Combine(staging, "assets/game_data/entities/worlds"));
            File.Copy(Path.Combine(game, "assets/game_data/entities/worlds/celestial_definitions.yml"), Path.Combine(staging, "assets/game_data/entities/worlds/celestial_definitions.yml"));
            File.Copy(Path.Combine(game, "assets/game_data/entities/worlds/universe.yml"), Path.Combine(staging, "assets/game_data/entities/worlds/universe.yml"));
            foreach (var resource in new[] { "worlds/celestial_resources.yml", "worlds/celestial_resources.schema.yml",
                         "items/resources.yml", "items/resources.schema.yml" })
            {
                var kind = resource.EndsWith(".schema.yml", StringComparison.Ordinal) ? "schemas" : "entities";
                var target = Path.Combine(staging, "assets/game_data", kind, resource);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(Path.Combine(game, "assets/game_data", kind, resource), target);
            }
            // TEMPORARY-TEST: CELESTIAL-PRESET-EXPLORATION-001
            // Remove the staged preset override once universe size and parallax settings are stable.
            var explorationPreset = Environment.GetEnvironmentVariable("CELESTIAL_EXPLORATION_PRESET");
            if (!string.IsNullOrWhiteSpace(explorationPreset))
                File.Copy(explorationPreset, Path.Combine(staging, "assets/game_data/exploration-preset.json"));
            File.Copy(Path.Combine(repository, "sMPGWM.Tests/UniverseSystem/celestial_smoke.gd"), Path.Combine(staging, "celestial_smoke.gd"));
            File.WriteAllText(Path.Combine(staging, "project.godot"), """
                config_version=5
                [application]
                config/name="sMPGWM celestial smoke"
                run/max_fps=120
                [autoload]
                LogManager="*res://addons/godot_advanced_logger/core/LogManager.cs"
                [dotnet]
                project/assembly_name="sMPGWM"
                [rendering]
                renderer/rendering_method="gl_compatibility"
                """);
            var configured = Environment.GetEnvironmentVariable("GODOT_BIN");
            var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "godot_engine/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe");
            var executable = !string.IsNullOrWhiteSpace(configured) ? configured : File.Exists(installed) ? installed : "godot";
            var start = new ProcessStartInfo(executable)
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = staging
            };
            var artifacts = Path.Combine(repository, "artifacts/universe");
            var universeSize = Environment.GetEnvironmentVariable("CELESTIAL_UNIVERSE_SIZE");
            if (!string.IsNullOrWhiteSpace(universeSize))
            {
                universeSize = sMPGWM.Scripts.GameConfigSystem.GameConfig.ParseUniverseSize(universeSize);
                artifacts = Path.Combine(artifacts, "configured-sizes", universeSize);
            }
            if (!string.IsNullOrWhiteSpace(explorationPreset))
                artifacts = Path.Combine(artifacts, "exploration-graphics", Path.GetFileNameWithoutExtension(explorationPreset));
            Directory.CreateDirectory(artifacts);
            foreach (var argument in new[] { "--path", staging, "--audio-driver", "Dummy", "--rendering-method", "gl_compatibility",
                "--rendering-driver", "opengl3", "--resolution", "1280x720", "--position", "-32000,-32000", "--disable-vsync",
                "--script", "res://celestial_smoke.gd", "--", "--celestial-factor=" + factor.ToString(CultureInfo.InvariantCulture),
                "--capture=" + Path.Combine(artifacts, "celestial-smoke-" + factor.ToString(CultureInfo.InvariantCulture) + ".png") })
                start.ArgumentList.Add(argument);
            if (!string.IsNullOrWhiteSpace(universeSize)) start.ArgumentList.Add("--universe-size=" + universeSize);
            if (!string.IsNullOrWhiteSpace(explorationPreset))
                start.ArgumentList.Add("--celestial-preset=res://assets/game_data/exploration-preset.json");
            // TEMPORARY-TEST: CELESTIAL-TEXTURE-EXPORT-001
            // Remove the optional export once universe size and parallax settings are stable.
            var overlapTextures = Environment.GetEnvironmentVariable("CELESTIAL_OVERLAP_TEXTURES");
            if (!string.IsNullOrWhiteSpace(overlapTextures))
            {
                var export = Path.Combine(overlapTextures, factor.ToString(CultureInfo.InvariantCulture));
                Directory.CreateDirectory(export);
                start.ArgumentList.Add("--overlap-textures=" + export);
            }
            start.Environment["APPDATA"] = Path.Combine(staging, "userdata");
            start.Environment["XDG_DATA_HOME"] = Path.Combine(staging, "userdata");
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                process.Kill(true);
                await process.WaitForExitAsync();
                throw new AssertionException("Celestial smoke timed out.\n" + await stdout + await stderr);
            }
            var output = await stdout + await stderr;
            File.WriteAllText(Path.Combine(artifacts, "celestial-smoke.log"), output);
            Assert.Multiple(() =>
            {
                Assert.That(process.ExitCode, Is.Zero, output);
                Assert.That(output, Does.Contain("CELESTIAL_SMOKE passed"), output);
                Assert.That(output, Does.Not.Contain("ERROR:"), output);
            });
            TestContext.Progress.WriteLine(output);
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

    private static void CopyTree(string source, string destination)
    {
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
        }
    }
}
