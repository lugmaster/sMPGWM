using Godot;

namespace sMPGWM.Scripts.GamePlaySystem;

public sealed record HostileSpawnRequest(string DefinitionId, Vector2 Position, float Rotation, int Faction)
{
    public int SquadId { get; init; }
    internal long StationId { get; init; }
}
