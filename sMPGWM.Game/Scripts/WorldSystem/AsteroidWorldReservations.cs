using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Scripts.WorldSystem;

public static class AsteroidWorldReservations
{
    public static AsteroidFieldExclusion[] Create(AsteroidCatalogue catalogue, WorldPopulationDefinition population,
        IReadOnlyList<SpaceStationSnapshot> stations)
    {
        var result = new List<AsteroidFieldExclusion>();
        var shipRadius = 0f;
        foreach (var ship in GameplayDefinitions.Current.Ships.All)
            foreach (var point in ship.ColliderPoints) shipRadius = Math.Max(shipRadius, point.Length());
        var spawnMargin = (float)catalogue.Generation.SpawnClearance + shipRadius;
        foreach (var player in population.Players)
            for (var i = 0; i < 10; i++) result.Add(new(player.Position(i), spawnMargin, "player spawn"));
        foreach (var agent in population.Agents) result.Add(new(agent.Position, agent.Radius + spawnMargin, "agent spawn"));
        var assets = SpaceStationPreparation.Current ?? throw new InvalidOperationException("Station assets are not ready.");
        foreach (var station in stations)
        {
            var definition = GameplayDefinitions.Current.SpaceStations.All[station.DefinitionIndex];
            var radius = assets.Get(station.DefinitionIndex).Radius;
            foreach (var hub in definition.HubPoints) radius = Math.Max(radius, hub.Length() + shipRadius);
            result.Add(new(station.Position, radius + (float)catalogue.Generation.StationClearance, "station and hub approaches"));
        }
        return result.ToArray();
    }
}
