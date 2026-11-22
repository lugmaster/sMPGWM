using Godot;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed record AsteroidFieldRequest(int FieldId, int PresetIndex, Vector2 Center);
