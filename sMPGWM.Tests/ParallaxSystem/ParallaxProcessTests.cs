using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.ParallaxSystem;

public sealed class ParallaxProcessTests
{
    [Test]
    public async Task CameraFlightAndSessionReplacementKeepBackgroundCoverageAndWorkBounded()
    {
        using var project = new GodotProject();
        var staging = project.Root;
        project.Stage("Scripts/ParallaxSystem", "assets/world");
        File.Copy(Path.Combine(GodotProject.Repository, "sMPGWM.Tests/ParallaxSystem/parallax_smoke.gd"), Path.Combine(staging, "parallax_smoke.gd"));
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
        var start = project.StartInfo("--headless",
            "--script", "res://parallax_smoke.gd");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var (exitCode, output) = await GodotProject.Run(start, timeout.Token);
        Assert.That(exitCode, Is.Zero, output);
        Assert.That(output, Does.Contain("PARALLAX_SMOKE passed").And.Not.Contain("ERROR:"), output);
    }
}
