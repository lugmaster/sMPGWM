using Godot;

namespace sMPGWM.Scripts.GamePlaySystem;

public sealed record HostileShipAgentState(Vector2 Origin, Vector2 Destination, int Waypoint)
{
    public int SquadId { get; init; }
    internal AgentRadarContact? RadarContact { get; init; }
}
