using Godot;
using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Scripts.WorldSystem;

public sealed record RestoredPlayerState(ParticipantBinding Binding)
{
    public Vector2? SpawnOrigin { get; init; }
    public float SpawnRotation { get; init; }
    public long RespawnDeadlineTick { get; init; } = -1;
}
