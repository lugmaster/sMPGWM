using System.Collections.Generic;

namespace sMPGWM.Scripts.UniverseSystem;

public sealed record UniverseCelestialDefinition(string Id, string SceneType, string ScenePath, bool Dither,
    int SourceResolution, Dictionary<string, bool> Layers, UniversePaletteGroup[] PaletteGroups,
    string[] Colors, UniverseBodyRole[] Roles, int[] Sizes, double Weight)
{
    public required string GameType { get; init; }
    public required bool SupportsSpaceStation { get; init; }
    public required string Name { get; init; }
}
