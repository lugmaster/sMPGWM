using Godot;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed record AsteroidFieldRecord(int FieldId, int PresetIndex, Vector2 Center, int InstanceCount);
