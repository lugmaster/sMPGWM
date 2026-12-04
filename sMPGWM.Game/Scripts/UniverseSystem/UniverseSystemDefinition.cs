using Godot;

namespace sMPGWM.Scripts.UniverseSystem;

public sealed record UniverseSystemDefinition(int Id, int SunId, Vector2 Position, float Radius, UniverseSystemSize Size);
