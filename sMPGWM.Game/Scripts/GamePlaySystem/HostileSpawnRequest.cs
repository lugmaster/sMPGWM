using Godot;
using sMPGWM.Scripts.LoadoutSystem;

namespace sMPGWM.Scripts.GamePlaySystem;

public sealed record HostileSpawnRequest(string DefinitionId, Vector2 Position, float Rotation, int Faction,
    ILoadout Loadout)
{
    public int SquadId { get; init; }
}
