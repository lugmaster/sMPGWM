using System;
using Godot;

namespace sMPGWM.Scripts.ToolSystem;

public readonly record struct AcceptedToolPulse(Guid Session, long Tick, int Shooter, ulong Item, long Sequence,
    ToolKind Kind, int Profile, int DurationTicks, Vector2 Origin, Vector2 Endpoint, Vector2 StrokeEnd);
