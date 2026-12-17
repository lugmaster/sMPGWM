using sMPGWM.Tests.Support;

namespace sMPGWM.Tests;

[TestFixture]
public sealed class KeyBindingStartupTests
{
    [Test]
    public async Task StartupCopiesValidDefaultsAndRefusesAnInvalidUserOverride()
    {
        using var project = new GodotProject();
        var staging = project.Root;
        project.Stage("Scripts/GameFlowSystem/GameFlowManager.cs", "Scripts/GameConfigSystem/ConfigLoader.cs",
            "Scripts/UtilitySystem/AbstractSingleton.cs");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var config = File.ReadAllText(Path.Combine(GodotProject.Game, "config/config.cfg")).Replace("reload_config_on_start = true", "reload_config_on_start = false", StringComparison.Ordinal);
        config = config.Replace("log_level_value = \"Debug\"", "log_level_value = \"Info\"", StringComparison.Ordinal);
        var section = config.IndexOf("[keybindings]", StringComparison.Ordinal);
        Assert.That(section, Is.GreaterThanOrEqualTo(0));
        Directory.CreateDirectory(Path.Combine(staging, "config"));
        File.WriteAllText(Path.Combine(staging, "config/config.cfg"), config);
        File.WriteAllText(Path.Combine(staging, "project.godot"), string.Join("\n", new[]
        {
            "config_version=5",
            "[application]",
            "config/name=\"sMPGWM configuration startup tests\"",
            "run/main_scene=\"res://startup.tscn\"",
            "[autoload]",
            "LogManager=\"*res://addons/godot_advanced_logger/core/LogManager.cs\"",
            "GameFlowManager=\"*res://Scripts/GameFlowSystem/GameFlowManager.cs\"",
            "ConfigLoader=\"*res://Scripts/GameConfigSystem/ConfigLoader.cs\"",
            "[dotnet]",
            "project/assembly_name=\"sMPGWM\"",
            "[rendering]",
            "renderer/rendering_method=\"gl_compatibility\""
        }));
        File.WriteAllText(Path.Combine(staging, "startup.tscn"), "[gd_scene format=3]\n[node name=\"Startup\" type=\"Node\"]\n");
        var firstRun = await GodotProject.Run(project.StartInfo("--headless", "--quit-after", "1"), timeout.Token);
        Assert.That(firstRun.ExitCode, Is.Zero, firstRun.Output);
        Assert.That(firstRun.Output, Does.Not.Contain("ERROR:").And.Not.Contain("Successfully loaded config values."));
        var userFiles = Directory.GetFiles(Path.Combine(staging, "userdata"), "config.cfg", SearchOption.AllDirectories);
        Assert.That(userFiles, Has.Length.EqualTo(1));
        File.WriteAllText(userFiles[0], config[..section] + "[keybindings]\nbindings = {}\n");
        var restart = await GodotProject.Run(project.StartInfo("--headless", "--quit-after", "1"), timeout.Token);
        Assert.That(restart.ExitCode, Is.EqualTo(1), restart.Output);
        Assert.That(restart.Output, Does.Contain("user://config/config.cfg"));
    }
}
