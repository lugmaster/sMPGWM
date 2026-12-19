using System.Diagnostics;

namespace sMPGWM.Tests.Support;

internal sealed class GodotProject : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("sMPGWM-tests-");
    internal string Root => _directory.FullName;
    internal static string Repository => Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../.."));
    internal static string Game => Path.Combine(Repository, "sMPGWM.Game");

    internal void Stage(params string[] paths)
    {
        var configuration = new DirectoryInfo(TestContext.CurrentContext.TestDirectory).Parent!.Name;
        Copy(".godot/mono/temp/bin/" + configuration, ".godot/mono/temp/bin/Debug");
        Copy("addons/godot_advanced_logger");
        Copy("default_bus_layout.tres");
        foreach (var path in paths) Copy(path);
    }

    internal void StageIntegration()
    {
        Stage("Scripts", "assets", "scenes", "config/config.cfg", ".godot/imported");
        File.WriteAllText(Path.Combine(Root, "project.godot"), """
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
            [gui]
            theme/custom="res://assets/ui/game_theme.tres"
            [rendering]
            renderer/rendering_method="gl_compatibility"
            """);
        File.WriteAllText(Path.Combine(Root, "tests.tscn"), """
            [gd_scene load_steps=2 format=3]
            [ext_resource type="Script" path="res://Scripts/UtilitySystem/Mocks/HeadlessTestHost.cs" id="1"]
            [node name="Tests" type="Node"]
            script = ExtResource("1")
            """);
    }

    private void Copy(string relative, string? destination = null)
    {
        var source = Path.Combine(Game, relative);
        var target = Path.Combine(Root, destination ?? relative);
        if (Directory.Exists(source))
        {
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                CopyFile(file, Path.Combine(target, Path.GetRelativePath(source, file)));
        }
        else CopyFile(source, target);

        static void CopyFile(string file, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(file, path);
        }
    }

    internal ProcessStartInfo StartInfo(params string[] arguments)
    {
        var executable = Environment.GetEnvironmentVariable("GODOT_BIN");
        if (string.IsNullOrWhiteSpace(executable))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var local = Path.Combine(home, "godot_engine/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe");
            executable = File.Exists(local) ? local : "godot";
        }
        var start = new ProcessStartInfo(executable)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Root
        };
        start.ArgumentList.Add("--path");
        start.ArgumentList.Add(Root);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        start.Environment["APPDATA"] = start.Environment["XDG_DATA_HOME"] = Path.Combine(Root, "userdata");
        return start;
    }

    internal static async Task<(int ExitCode, string Output)> Run(ProcessStartInfo start, CancellationToken cancellation)
    {
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(cancellation); }
        catch (OperationCanceledException)
        {
            process.Kill(true);
            await process.WaitForExitAsync();
            throw;
        }
        var output = await stdout + await stderr;
        return (process.ExitCode, output.Length <= 65536 ? output : output[..16384] + "\n[Output truncated]\n" + output[^49152..]);
    }

    public void Dispose() => _directory.Delete(true);
}
