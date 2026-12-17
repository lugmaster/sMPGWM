using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Scripts.SpaceStationSystem;

public static class SpaceStationPlacement
{
    public const string Algorithm = "planet-id-services-angle64-clearance64-distance1.6-v4";

    public static SpaceStationInstance[] GenerateServices(UniverseManifest universe,
        IReadOnlyList<SpaceStationDefinition> definitions, Func<int, float> radiusForDefinition,
        Func<Vector2, float, bool> clear, int? fixtureIndex = null)
    {
        var result = new List<SpaceStationInstance>();
        bool Clear(Vector2 position, float radius)
        {
            if (!clear(position, radius)) return false;
            foreach (var station in result)
            {
                var separation = radius + radiusForDefinition(station.DefinitionIndex) + 64;
                if (position.DistanceSquaredTo(station.Position) < separation * separation) return false;
            }
            return true;
        }
        for (var index = 0; index < definitions.Count; index++)
        {
            var definition = definitions[index];
            if (definition.Id != "trading_station" && definition.CraftingRecipeIds.Count == 0 &&
                definition.UpgradeEquipmentCategoryIds.Count == 0) continue;
            var stations = Generate(universe, definition, index, radiusForDefinition(index), Clear, result.Count + 1L);
            if (result.Count + stations.Length > SpaceStationSnapshot.MaxStations)
                throw new ArgumentException("Too many stations.");
            result.AddRange(stations);
        }
        if (fixtureIndex is { } fixture)
        {
            if (result.Count >= SpaceStationSnapshot.MaxStations) throw new ArgumentException("Too many stations.");
            var radius = radiusForDefinition(fixture);
            var position = FindNearSpawn(universe, radius, Clear);
            result.Add(new SpaceStationInstance(result.Count + 1L, fixture, universe.SpawnBodyId,
                position, definitions[fixture], 0));
        }
        return result.ToArray();
    }

    private static Vector2 FindNearSpawn(UniverseManifest universe, float radius, Func<Vector2, float, bool> clear)
    {
        var distance = 1800f;
        foreach (var body in universe.Bodies)
            if (body.Id == universe.SpawnBodyId)
                distance = Math.Max(distance, CelestialFootprint.Radius(body, universe.ParallaxFactor) + radius + 64);
        for (var ring = 0; ring < 128; ring++)
        for (var direction = 0; direction < 64; direction++)
        {
            var offset = Vector2.Up.Rotated(direction * (MathF.Tau / 64)) * (distance + ring * 256);
            var position = universe.SpawnPosition + offset;
            if (ClearCelestials(universe, position, radius) && clear(position, radius)) return position;
        }
        throw new InvalidOperationException("No clear station placement near the player spawn.");
    }

    public static SpaceStationInstance[] Generate(UniverseManifest universe, SpaceStationDefinition definition,
        int definitionIndex, float stationRadius, Func<Vector2, float, bool> clear, long firstStationId = 1)
    {
        if (!float.IsFinite(stationRadius) || stationRadius <= 0) throw new ArgumentOutOfRangeException(nameof(stationRadius));
        var planets = new List<UniverseBody>();
        foreach (var body in universe.Bodies)
            if (body.Role == UniverseBodyRole.Planet &&
                universe.Celestials[body.CelestialIndex].SupportsSpaceStation) planets.Add(body);
        if (planets.Count > SpaceStationSnapshot.MaxStations) throw new ArgumentException("Too many stations.");
        planets.Sort(static (left, right) => left.Id.CompareTo(right.Id));
        var result = new SpaceStationInstance[planets.Count];
        for (var index = 0; index < result.Length; index++)
        {
            var planet = planets[index];
            var initialAngle = unchecked((uint)planet.Id * 2654435761u) % 64;
            var baseDistance = CelestialFootprint.Radius(planet, universe.ParallaxFactor) + stationRadius + 64;
            var placed = false;
            for (var ring = 0; ring < 128 && !placed; ring++)
            for (var direction = 0; direction < 64; direction++)
            {
                var angle = (initialAngle + direction) * (MathF.Tau / 64);
                var distance = (baseDistance + ring * Math.Max(64, stationRadius * 2)) * 1.6f;
                var position = planet.Position + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * distance;
                if (!position.IsFinite() || !ClearCelestials(universe, position, stationRadius) || !clear(position, stationRadius)) continue;
                var overlaps = false;
                for (var prior = 0; prior < index; prior++)
                    if (result[prior].Position.DistanceSquaredTo(position) < (stationRadius * 2 + 64) * (stationRadius * 2 + 64))
                    { overlaps = true; break; }
                if (overlaps) continue;
                result[index] = new SpaceStationInstance(checked(firstStationId + index), definitionIndex, planet.Id, position, definition, 0);
                placed = true;
                break;
            }
            if (!placed) throw new InvalidOperationException($"No clear station placement near planet {planet.Id}.");
        }
        return result;
    }

    private static bool ClearCelestials(UniverseManifest universe, Vector2 position, float radius)
    {
        foreach (var body in universe.Bodies)
        {
            var separation = CelestialFootprint.Radius(body, universe.ParallaxFactor) + radius + 32;
            if (position.DistanceSquaredTo(body.Position) < separation * separation) return false;
        }
        return true;
    }
}
