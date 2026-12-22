using Godot;

namespace sMPGWM.Scripts.WorldSystem;

internal readonly record struct WorldLootMotion(long Id, long Revision, long ContainerRevision, Vector2 Position, Vector2 Drift);
