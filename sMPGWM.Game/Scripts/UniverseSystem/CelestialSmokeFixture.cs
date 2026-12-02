using System;
using System.Globalization;
using Godot;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.ParallaxSystem;

namespace sMPGWM.Scripts.UniverseSystem;

// TEST-SUPPORT-CLASS: UNIVERSE-CELESTIAL-GRAPHICS-001
// Tests: sMPGWM.Tests.UniverseSystem.CelestialProcessTests
// Tests: sMPGWM.Tests/UniverseSystem/celestial_smoke.gd
public partial class CelestialSmokeFixture : Node
{
    private UniverseManifest _manifest = null!;

    public override void _Ready()
    {
        const string factorArgument = "--celestial-factor=";
        const string sizeArgument = "--universe-size=";
        const string presetArgument = "--celestial-preset=";
        string? presetPath = null;
        foreach (var argument in OS.GetCmdlineUserArgs())
        {
            if (argument.StartsWith(sizeArgument, StringComparison.Ordinal))
                typeof(GameConfig).GetProperty(nameof(GameConfig.UniverseSize))!.SetValue(null,
                    GameConfig.ParseUniverseSize(argument[sizeArgument.Length..]));
            if (argument.StartsWith(presetArgument, StringComparison.Ordinal)) presetPath = argument[presetArgument.Length..];
            if (!argument.StartsWith(factorArgument, StringComparison.Ordinal)) continue;
            var factor = GameConfig.ParseCelestialParallaxPercent(double.Parse(argument[factorArgument.Length..], CultureInfo.InvariantCulture) * 100);
            typeof(GameConfig).GetProperty(nameof(GameConfig.CelestialParallaxFactor))!.SetValue(null, factor);
        }
        _manifest = presetPath == null ? UniverseGenerator.GenerateDefault()
            : UniverseGenerator.Generate(UniversePreset.Parse(FileAccess.GetFileAsString(presetPath)));
        var presenter = new CelestialPresenter
        {
            Name = "Presenter",
            LayerOrder = SpaceLayerOrder.Default
        };
        presenter.Configure(_manifest);
        AddChild(presenter);
    }

    public int BodyCount() => _manifest.Bodies.Length;
    public long TextureBudgetBytes() => UniverseStreamingConfig.TextureBudgetBytes;
    public Vector2 BodyPosition(int index) => _manifest.Bodies[index].Position;
    public float BodyRadius(int index) => _manifest.Bodies[index].Radius;
    public int BodyResolution(int index) => CelestialTextureFactory.Resolution(_manifest.Bodies[index], _manifest.Celestials[_manifest.Bodies[index].CelestialIndex]);
    public int BodySourceResolution(int index) => _manifest.Celestials[_manifest.Bodies[index].CelestialIndex].SourceResolution;
    public Vector2 SpawnPosition() => _manifest.SpawnPosition;
    public int SpawnBodyId() => _manifest.SpawnBodyId;
}
