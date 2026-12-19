using sMPGWM.Tests.Support;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests;

public sealed class ConcurrentStartupTests
{
    [Test]
    public async Task ThreeInstancesShareUserFilesDuringFreshAndRepeatedStartup()
    {
        using var project = new GodotProject();
        var staging = project.Root;
        project.Stage("Scripts", "assets", "scenes", ".godot/imported");
        Directory.CreateDirectory(Path.Combine(staging, "config"));
        var config = File.ReadAllText(Path.Combine(GodotProject.Game, "config/config.cfg"));
        config = System.Text.RegularExpressions.Regex.Replace(config, @"reload_config_on_start\s*=\s*(true|false)",
            "reload_config_on_start = false");
        File.WriteAllText(Path.Combine(staging, "config/config.cfg"), config);
        File.WriteAllText(Path.Combine(staging, "project.godot"), """
            config_version=5
            [application]
            config/name="sMPGWM concurrent startup tests"
            run/main_scene="res://startup.tscn"
            [autoload]
            LogManager="*res://addons/godot_advanced_logger/core/LogManager.cs"
            StartupGate="*res://startup_gate.gd"
            GameFlowManager="*res://Scripts/GameFlowSystem/GameFlowManager.cs"
            ConfigLoader="*res://Scripts/GameConfigSystem/ConfigLoader.cs"
            IconDefinitions="*res://Scripts/UtilitySystem/UiComponents/IconDefinitions.cs"
            DefinitionStartup="*res://Scripts/GameplayDataSystem/DefinitionStartup.cs"
            MusicPlayer="*res://Scripts/AudioSystem/MusicPlayer.cs"
            [dotnet]
            project/assembly_name="sMPGWM"
            [rendering]
            renderer/rendering_method="gl_compatibility"
            """);
        File.WriteAllText(Path.Combine(staging, "startup.tscn"), "[gd_scene format=3]\n[node name=\"Startup\" type=\"Node\"]\n");
        File.WriteAllText(Path.Combine(staging, "startup_gate.gd"), """
            extends Node
            func _enter_tree() -> void:
                var gate := "res://gates/" + OS.get_cmdline_user_args()[0]
                var ready := FileAccess.open(gate + "/" + str(OS.get_process_id()), FileAccess.WRITE)
                ready.close()
                var deadline := Time.get_ticks_msec() + 30000
                while not FileAccess.file_exists(gate + "/go"):
                    if Time.get_ticks_msec() >= deadline:
                        get_tree().quit(1)
                        return
                    OS.delay_msec(5)
            """);

        await StartThree(project, 0);
        await StartThree(project, 1);
        config = config.Replace("reload_config_on_start = false", "reload_config_on_start = true", StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(staging, "config/config.cfg"), config);
        await StartThree(project, 2);

        var userConfigs = Directory.GetFiles(Path.Combine(staging, "userdata"), "config.cfg", SearchOption.AllDirectories);
        Assert.That(userConfigs, Has.Length.EqualTo(1));
        Assert.That(File.ReadAllText(userConfigs[0]), Is.EqualTo(config));
        var userConfigDirectory = Path.GetDirectoryName(userConfigs[0])!;
        var expectedFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        AddExpected(GameplayCatalogueLoader.ShipSource);
        AddExpected(GameplayCatalogueLoader.SpaceStationSource);
        AddExpected(ItemCatalogueLoader.CategorySource);
        AddExpected(ItemCatalogueLoader.TabSource);
        AddExpected(MusicLibrary.Source);
        foreach (var source in GameplayCatalogueLoader.Sources) AddExpected(source);
        foreach (var source in ItemCatalogueLoader.ItemSources) AddExpected(source);
        var userFiles = Directory.GetFiles(Path.Combine(staging, "userdata"), "*.yml", SearchOption.AllDirectories);
        Assert.That(userFiles, Is.EquivalentTo(expectedFiles.Keys));
        foreach (var file in userFiles)
            Assert.That(File.ReadAllText(file), Is.EqualTo(File.ReadAllText(expectedFiles[file])),
                Path.GetRelativePath(userConfigDirectory, file));

        void AddExpected(CatalogueSource source)
        {
            var destination = Path.GetFullPath(Path.Combine(userConfigDirectory, source.UserDirectory, source.FileName));
            var authored = Path.Combine(GodotProject.Game, "assets/game_data/entities", source.DefaultDirectory, source.FileName);
            expectedFiles.Add(destination, authored);
        }
        Assert.That(Directory.GetFiles(Path.Combine(staging, "userdata"), "*.tmp", SearchOption.AllDirectories), Is.Empty);
    }

    private static async Task StartThree(GodotProject project, int round)
    {
        var gate = Path.Combine(project.Root, "gates", round.ToString());
        Directory.CreateDirectory(gate);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var instances = new List<Task<(int ExitCode, string Output)>>();
        try
        {
            for (var index = 0; index < 3; index++)
                instances.Add(GodotProject.Run(project.StartInfo("--headless", "--quit-after", "1", "--", round.ToString()), timeout.Token));

            while (Directory.GetFiles(gate).Length < instances.Count)
            {
                foreach (var task in instances)
                    if (task.IsCompleted) Assert.Fail($"Instance exited before startup gate.\n{(await task).Output}");
                await Task.Delay(10, timeout.Token);
            }
            File.WriteAllText(Path.Combine(gate, "go"), "");
            foreach (var (exitCode, output) in await Task.WhenAll(instances))
            {
                Assert.That(exitCode, Is.Zero, $"Round {round}\n{output}");
                Assert.That(output, Does.Contain("Gameplay definitions ready: catalogues="), output);
                Assert.That(output, Does.Not.Contain("Compatibility hashes:"), output);
                Assert.That(output, Does.Not.Contain("Failed to prepare definitions"), output);
                Assert.That(output, Does.Not.Contain("Music disabled"), output);
            }
        }
        finally
        {
            await timeout.CancelAsync();
            Task cleanup = Task.WhenAll(instances);
            await cleanup.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}
