using Godot;

namespace sMPGWM.Scripts.WorldSystem;

public sealed record AgentSpawnerDefinition(
    string ShipId,
    Vector2 Position,
    float Rotation,
    int Faction,
    int SquadId,
    string LoadoutId,
    int MaximumPopulation,
    double IntervalMs,
    float Radius);
