using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Scripts.WorldSystem;

public static class AsteroidWorldReservations
{
    public static AsteroidFieldExclusion[] Create(AsteroidCatalogue catalogue, WorldPopulationDefinition population,
        IReadOnlyList<SpaceStationSnapshot> stations)
    {
        var result = new List<AsteroidFieldExclusion>();
        var shipRadius = ShipPreparation.MaximumHullRadius(GameplayDefinitions.Current.Ships.All);
        var spawnMargin = (float)catalogue.Generation.SpawnClearance + shipRadius;
        foreach (var player in population.Players)
            for (var i = 0; i < 10; i++) result.Add(new(player.Position(i), spawnMargin, "player spawn"));
        var assets = SpaceStationPreparation.Current ?? throw new InvalidOperationException("Station assets are not ready.");
        foreach (var station in stations)
        {
            var definition = GameplayDefinitions.Current.SpaceStations.All[station.DefinitionIndex];
            var radius = assets.Get(station.DefinitionIndex).Radius;
            foreach (var spawner in definition.Spawners)
                result.Add(new(station.Position, spawner.MinimumDistance(radius) + spawner.Radius + spawnMargin, "station agent spawn"));
            foreach (var hub in definition.Presentation.HubPoints) radius = Math.Max(radius, hub.Length() + shipRadius);
            result.Add(new(station.Position, radius + (float)catalogue.Generation.StationClearance, "station and hub approaches"));
        }
        return result.ToArray();
    }
}
