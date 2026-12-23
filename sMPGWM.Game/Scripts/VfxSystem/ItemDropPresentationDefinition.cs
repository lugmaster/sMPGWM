using Godot;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.VfxSystem;

public sealed record ItemDropPresentationDefinition(string Id, string TexturePath, Color? Tint)
    : GameplayDefinition(Id, Id, "", null);
