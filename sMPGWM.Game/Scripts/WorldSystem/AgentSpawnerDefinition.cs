using System;
using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using static sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitionParser;

namespace sMPGWM.Scripts.WorldSystem;

public sealed record AgentSpawnerDefinition(string SpawningId, ShipDefinition Ship, int SquadId, int Count,
    int MaxSpawned, double IntervalMs, float Radius)
{
    public string ShipId => Ship.Id;

    internal float MinimumDistance(float stationRadius) =>
        stationRadius + Mathf.Sqrt(ShipPreparation.Get(Ship.Presentation).ColliderRadiusSquared) + 8;

    internal static AgentSpawnerDefinition Parse(JToken row, DefinitionSet<ShipDefinition> ships)
    {
        var id = Text(row, "SpawningId");
        var ship = RequiredReference(row, "ShipId", ships);
        if (ship.Enemy == null)
            throw new ArgumentException($"SpawningId '{id}': ShipId '{ship.Id}' must identify an enemy ship.");
        var squad = (int)row["SquadId"]!;
        var count = (int)row["Count"]!;
        var maximum = (int)row["MaxSpawned"]!;
        var interval = Number(row, "IntervalMs");
        var radius = (float)Number(row, "Radius");
        if (count < 1 || count > maximum || maximum > WorldTopology.MaxEntities)
            throw new ArgumentException($"SpawningId '{id}': Count must be positive and cannot exceed MaxSpawned ({maximum}).");
        if (squad < 0 || interval <= 0 || !float.IsFinite(radius) || radius < 0)
            throw new ArgumentException($"SpawningId '{id}': invalid SquadId, IntervalMs or Radius.");
        return new AgentSpawnerDefinition(id, ship, squad, count, maximum, interval, radius);
    }
}
