using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.VfxSystem;

public sealed record SoundEffectDefinition(string Id, string SoundPath) : GameplayDefinition(Id, Id, "", null);
