using Godot;

namespace sMPGWM.Scripts.ShipSystem;

public sealed record ShipSpawnRecord(int PeerId, string EntityId, string ShipId, Vector2 Position, float Rotation, Vector2 Velocity);
