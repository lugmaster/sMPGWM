using Godot;

namespace sMPGWM.Scripts.ShipSystem;

/// <summary>Construction state without participant ownership. Bindings are carried separately.</summary>
public sealed record EntitySpawnRecord(string EntityId, string ShipId, Vector2 Position, float Rotation, Vector2 Velocity)
{
    public static EntitySpawnRecord From(ShipSpawnRecord record) =>
        new(record.EntityId, record.ShipId, record.Position, record.Rotation, record.Velocity);
}
