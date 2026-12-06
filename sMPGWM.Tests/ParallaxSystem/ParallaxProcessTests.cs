using System.Diagnostics;

namespace sMPGWM.Tests.ParallaxSystem;

public sealed class ParallaxProcessTests
{
    [Test]
    public async Task CameraFlightAndSessionReplacementKeepBackgroundCoverageAndWorkBounded()
    {
        var repository = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../.."));
        var game = Path.Combine(repository, "sMPGWM.Game");
        var configuration = new DirectoryInfo(TestContext.CurrentContext.TestDirectory).Parent!.Name;
        var staging = Path.Combine(Path.GetTempPath(), "sMPGWM-parallax-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            foreach (var directory in new[] { ".godot/mono/temp/bin/" + configuration, "Scripts/ParallaxSystem", "addons/godot_advanced_logger", "assets/world" })
                CopyTree(Path.Combine(game, directory), Path.Combine(staging, directory == ".godot/mono/temp/bin/" + configuration ? ".godot/mono/temp/bin/Debug" : directory));
            File.Copy(Path.Combine(repository, "sMPGWM.Tests/ParallaxSystem/parallax_smoke.gd"), Path.Combine(staging, "parallax_smoke.gd"));
            File.WriteAllText(Path.Combine(staging, "project.godot"), """
                config_version=5
                [application]
                config/name="sMPGWM parallax smoke"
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
                CreateNoWindow = true, WorkingDirectory = staging
            };
            foreach (var argument in new[] { "--headless", "--path", staging, "--script", "res://parallax_smoke.gd" })
                start.ArgumentList.Add(argument);
            start.Environment["APPDATA"] = Path.Combine(staging, "userdata");
            start.Environment["XDG_DATA_HOME"] = Path.Combine(staging, "userdata");
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                process.Kill(true);
                await process.WaitForExitAsync();
                throw new AssertionException("Parallax smoke timed out.\n" + await stdout + await stderr);
            }
            var output = await stdout + await stderr;
            Assert.Multiple(() =>
            {
                Assert.That(process.ExitCode, Is.Zero, output);
                Assert.That(output, Does.Contain("PARALLAX_SMOKE passed"), output);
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
