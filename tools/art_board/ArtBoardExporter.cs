using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Godot;
using Newtonsoft.Json;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.ArtBoard;

public partial class ArtBoardExporter : Node
{
    public override async void _Ready()
    {
        try
        {
            if (DisplayServer.GetName() == "headless")
                throw new InvalidOperationException("Orb shaders require a graphics renderer; use the unattended launcher.");
            var args = OS.GetCmdlineUserArgs();
            if (args.Length != 1 || !Path.IsPathFullyQualified(args[0]))
                throw new ArgumentException("Expected one absolute sample output directory.");
            var directory = args[0];
            Directory.CreateDirectory(directory);
            var samples = new List<ArtBoardSample>();
            await ExportOrbs(directory, samples);
            GameAssetSamples.Export(directory, samples);
            System.IO.File.WriteAllText(Path.Combine(directory, "manifest.json"),
                JsonConvert.SerializeObject(samples, Formatting.Indented));
            GD.Print($"ART_BOARD_EXPORTED {samples.Count} samples");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private async Task ExportOrbs(string directory, List<ArtBoardSample> samples)
    {
        var preset = UniversePreset.LoadDefault();
        using var baker = new CelestialTextureBaker(this, preset.Orbs, 512);
        for (var index = 0; index < preset.Orbs.Length; index++)
        {
            var orb = preset.Orbs[index];
            var lighting = new HashSet<bool>();
            foreach (var role in orb.Roles)
            {
                var fullLight = role == UniverseBodyRole.Sun;
                if (!lighting.Add(fullLight)) continue;
                // Fixed preview inputs isolate the saved art recipe from world layout randomness.
                var body = new UniverseBody(index, -1, 0, role, Vector2.Zero, 256, 256,
                    index, 1, 0, 0, new Vector2(1, 0.5f), fullLight);
                baker.Begin(body);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var texture = baker.Complete();
                using var image = texture.GetImage();
                if (image.IsInvisible()) throw new InvalidOperationException("Empty orb capture: " + orb.Name);
                var filename = $"orb-{index:D3}-{(fullLight ? "sun" : "shaded")}.png";
                var error = image.SavePng(Path.Combine(directory, filename));
                if (error != Error.Ok) throw new IOException("Cannot save orb: " + error);
                samples.Add(new ArtBoardSample("Orb presets", orb.Name,
                    $"{orb.SceneType} / {(fullLight ? "sun lighting" : "directional lighting")} / seed 1 / frame 0",
                    UniversePreset.DefaultPath + "#" + orb.Id, filename, orb.Colors));
                GD.Print("Orb: " + orb.Name);
            }
        }
    }
}
