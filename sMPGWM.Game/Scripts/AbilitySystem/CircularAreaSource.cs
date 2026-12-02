using Godot;

namespace sMPGWM.Scripts.AbilitySystem;

public sealed record CircularAreaSource(int Id, Vector2 Position, float Radius, string? BehaviourId);
