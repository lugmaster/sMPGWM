using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Scripts.SpaceStationSystem;

public static class SpaceStationPlacement
{
    public const string Algorithm = "planet-id-angle64-clearance64-distance1.6-v2";

    public static SpaceStationInstance[] Generate(UniverseManifest universe, SpaceStationDefinition definition,
        int definitionIndex, float stationRadius, Func<Vector2, float, bool> clear)
    {
        if (!float.IsFinite(stationRadius) || stationRadius <= 0) throw new ArgumentOutOfRangeException(nameof(stationRadius));
        var planets = new List<UniverseBody>();
        foreach (var body in universe.Bodies)
            if (body.Role == UniverseBodyRole.Planet &&
                universe.Celestials[body.CelestialIndex].GameType is not ("dark" or "lava" or "sun")) planets.Add(body);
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
                result[index] = new SpaceStationInstance(index + 1L, definitionIndex, planet.Id, position, definition, 0);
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
