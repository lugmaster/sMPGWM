using System;
using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using static sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitionParser;

namespace sMPGWM.Scripts.WorldSystem;

public sealed record AgentSpawnerDefinition(string Id, ShipDefinition Ship, int SquadId, int MaximumPopulation,
    double IntervalMs, float Radius) : GameplayDefinition(Id, Id, string.Empty, null)
{
    public string ShipId => Ship.Id;

    internal float MinimumDistance(float stationRadius) =>
        stationRadius + Mathf.Sqrt(ShipPreparation.Get(Ship.Presentation).ColliderRadiusSquared) + 8;

    internal static AgentSpawnerDefinition Parse(JToken row, DefinitionSet<ShipDefinition> ships)
    {
        var shipId = Text(row, "ShipId");
        if (!ships.TryGetById(shipId, out var ship) || ship.Enemy == null)
            throw new ArgumentException($"ShipId '{shipId}' must identify an enemy ship.");
        var squad = (int)row["SquadId"]!;
        var maximum = (int)row["MaximumPopulation"]!;
        var interval = Number(row, "IntervalMs");
        var radius = (float)Number(row, "Radius");
        if (squad < 0 || maximum is < 1 or > WorldTopology.MaxEntities || interval <= 0 ||
            !float.IsFinite(radius) || radius < 0)
            throw new ArgumentException("Invalid agent spawner limits.");
        return new AgentSpawnerDefinition(Text(row, "Id"), ship, squad, maximum, interval, radius);
    }
}
