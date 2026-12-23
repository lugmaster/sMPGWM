using Godot;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.VfxSystem;

public sealed record ToolPresentationDefinition(string Id, string BeamScenePath, string BeamShaderPath,
    Color MiningColor, Color RepairingColor, SoundEffectDefinition? PulseSound, SoundEffectDefinition? MiningLoopSound, int Index)
    : GameplayDefinition(Id, Id, "", null);
