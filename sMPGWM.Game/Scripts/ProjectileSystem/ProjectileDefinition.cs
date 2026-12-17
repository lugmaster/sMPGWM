using System;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using static sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitionParser;

namespace sMPGWM.Scripts.ProjectileSystem;

public sealed record ProjectileDefinition(string Id, string DisplayName, string Description,
    ProjectileFlightDefinition Flight, float BlastRadius, AbilitySourceEntry[] Abilities)
    : GameplayDefinition(Id, DisplayName, Description, null)
{
    internal static ProjectileDefinition Parse(JToken row, DefinitionSet<ProjectileFlightDefinition> flights)
    {
        var flightId = Text(row, "FlightId");
        if (!flights.TryGetById(flightId, out var flight))
            throw new ArgumentException($"FlightId: unknown reference '{flightId}'.");
        var radius = 0f;
        if (row["BlastRadius"] != null)
        {
            radius = (float)Number(row, "BlastRadius");
            if (radius <= 0 || radius > MathF.Sqrt(float.MaxValue))
                throw new ArgumentException("BlastRadius must be positive and within the supported range.");
        }
        return new(Text(row, "Id"), Text(row, "DisplayName"), Text(row, "Description"), flight, radius,
            GameplayDefinitionParser.Abilities(row["Abilities"]));
    }
}
