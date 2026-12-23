using Godot;

namespace sMPGWM.Scripts.ToolSystem;

public readonly record struct ToolPulse(long Tick, string Shooter, ulong Item, long Sequence,
    ToolKind Kind, int Profile, int DurationTicks, Vector2 Origin, Vector2 Endpoint, Vector2 StrokeEnd);
