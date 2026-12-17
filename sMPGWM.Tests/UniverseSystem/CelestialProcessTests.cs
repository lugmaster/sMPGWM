using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.UniverseSystem;

public sealed class CelestialProcessTests
{
    [Test, Category("Graphics")]
    public async Task ActualPinnedShadersRenderEveryBodyAndKeepFlightCacheBounded()
    {
        using var project = new GodotProject();
        var staging = project.Root;
        project.Stage("Scripts/UniverseSystem", "assets/world/celestial", "assets/game_data");
        File.Copy(Path.Combine(GodotProject.Repository, "sMPGWM.Tests/UniverseSystem/celestial_smoke.gd"), Path.Combine(staging, "celestial_smoke.gd"));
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
        var start = project.StartInfo("--audio-driver", "Dummy", "--rendering-method", "gl_compatibility",
            "--rendering-driver", "opengl3", "--resolution", "1280x720", "--position", "-32000,-32000", "--disable-vsync",
            "--script", "res://celestial_smoke.gd");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var (exitCode, output) = await GodotProject.Run(start, timeout.Token);
        Assert.That(exitCode, Is.Zero, output);
        Assert.That(output, Does.Contain("CELESTIAL_SMOKE passed").And.Not.Contain("ERROR:"), output);
    }
}
