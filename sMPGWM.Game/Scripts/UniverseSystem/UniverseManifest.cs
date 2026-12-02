using Godot;

namespace sMPGWM.Scripts.UniverseSystem;

public sealed record UniverseManifest(long Seed, string Identity, Vector2 Bounds, Vector2 SpawnPosition,
    int SpawnBodyId, UniverseBody[] Bodies, UniverseSystemDefinition[] Systems, UniverseCelestialDefinition[] Celestials)
{
    public string Size { get; init; } = "";
    public string Layout { get; init; } = "";
    public float ParallaxFactor { get; init; } = GameConfigSystem.GameConfig.CelestialParallaxFactor;
    public CelestialResourceCatalogue Resources { get; init; } = CelestialResourceCatalogue.Empty;
}
