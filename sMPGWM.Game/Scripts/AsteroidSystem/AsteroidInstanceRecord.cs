using Godot;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed record AsteroidInstanceRecord(long InstanceId, int FieldId, int AppearanceIndex, Vector2 Position, float Rotation);
