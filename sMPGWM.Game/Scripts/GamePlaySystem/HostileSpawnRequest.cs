using System;
using Godot;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.GamePlaySystem;

public sealed record HostileSpawnRequest(string DefinitionId, Vector2 Position, float Rotation, int Faction,
    Action<ShipController, InventoryController> InitializeLoadout)
{
    public int SquadId { get; init; }
}
