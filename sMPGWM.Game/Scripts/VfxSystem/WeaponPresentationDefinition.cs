using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.VfxSystem;

public sealed record WeaponPresentationDefinition(string Id, int Index) : GameplayDefinition(Id, Id, "", null)
{
    public required string FireSoundPath { get; init; }
    public required string MuzzleScenePath { get; init; }
    public required string MuzzleAnimation { get; init; }
    public required string TracerScenePath { get; init; }
    public required int TracerDurationMs { get; init; }
    public required string ImpactScenePath { get; init; }
    public required string ImpactAnimation { get; init; }
    public string? MuzzleShaderPath { get; init; }
    public string? TracerShaderPath { get; init; }
    public string? ImpactShaderPath { get; init; }
    public int MuzzleCapacity { get; init; }
    public int TracerCapacity { get; init; }
    public int ImpactCapacity { get; init; }
}
