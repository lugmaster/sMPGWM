using System;
using Godot;

namespace sMPGWM.Scripts.GamePlaySystem;

public sealed record HostileShipAgentState(Vector2 Origin, Vector2 Destination, int Waypoint)
{
    public int SquadId { get; init; }
    internal long StationId { get; init; }
    internal Guid TargetInstance { get; init; }
    internal (Guid Attacker, long Tick, bool Redirect)? DamageAlert { get; init; }
    internal long? DetectionTick { get; init; }
    internal Vector2? AimPosition { get; init; }
    internal (long Tick, Vector2 Position)[] Observations { get; init; } = [];
}
