using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.VfxSystem;

public sealed record SoundEffectDefinition(string Id, IReadOnlyList<string> SoundPaths, IReadOnlyList<float> PitchScales)
    : GameplayDefinition(Id, Id, "", null);
