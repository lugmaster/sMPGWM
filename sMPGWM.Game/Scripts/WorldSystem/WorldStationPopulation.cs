using System;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Scripts.WorldSystem;

public static class WorldStationPopulation
{
    public static SpaceStationSnapshot[] Generate(UniverseManifest universe, WorldPopulationDefinition? population)
    {
        var assets = SpaceStationPreparation.Current ?? throw new InvalidOperationException("Station assets are not ready.");
        var definitions = GameplayDefinitions.Current.SpaceStations.All;
        bool Clear(Vector2 position, float radius)
        {
            if (population == null) return true;
            foreach (var player in population.Players)
                for (var slot = 0; slot < 10; slot++)
                    if (position.DistanceSquaredTo(player.Position(slot)) < (radius + 256) * (radius + 256)) return false;
            return true;
        }
        var radii = new float[definitions.Count];
        for (var index = 0; index < definitions.Count; index++)
        {
            var hull = assets.Get(index).Radius;
            radii[index] = hull;
            foreach (var spawner in definitions[index].Spawners)
                radii[index] = Math.Max(radii[index], spawner.MinimumDistance(hull) + spawner.Radius);
        }
        int? fixtureIndex = population?.SpawnStationId is { } id
            ? GameplayDefinitions.Current.SpaceStations.GetIndexById(id) : null;
        var stations = SpaceStationPlacement.GenerateServices(universe, definitions, index => radii[index], Clear, fixtureIndex);
        var snapshots = new SpaceStationSnapshot[stations.Length];
        for (var i = 0; i < snapshots.Length; i++) snapshots[i] = SpaceStationSnapshot.Capture(stations[i]);
        return snapshots;
    }
}
