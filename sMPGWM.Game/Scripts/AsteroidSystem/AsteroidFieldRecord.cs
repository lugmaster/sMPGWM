using Godot;
namespace sMPGWM.Scripts.AsteroidSystem;
public sealed record AsteroidFieldRecord(int FieldId, int PresetIndex, Vector2 Center, int InstanceCount)
{
    public float Radius { get; init; }
    public int SystemId { get; init; } = -1;
}
