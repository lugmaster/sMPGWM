using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using static sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitionParser;

namespace sMPGWM.Scripts.WorldSystem;

public sealed record SpawningDefinition : GameplayDefinition
{
    public int MaxSpawned { get; }
    public IReadOnlyList<AgentSpawnerDefinition> Spawnings { get; }
    internal int PopulationLimit { get; }

    private SpawningDefinition(string id, int maxSpawned, AgentSpawnerDefinition[] spawnings, int total)
        : base(id, id, string.Empty, null)
    {
        MaxSpawned = maxSpawned;
        Spawnings = Array.AsReadOnly(spawnings);
        PopulationLimit = Math.Min(maxSpawned, total);
    }

    internal float MaximumSpawnDistance(float stationRadius)
    {
        var maximum = stationRadius;
        for (var i = 0; i < Spawnings.Count; i++)
        {
            var entry = Spawnings[i];
            maximum = Math.Max(maximum, entry.MinimumDistance(stationRadius) + entry.Radius);
        }
        return maximum;
    }

    internal static SpawningDefinition Parse(JToken row, DefinitionSet<ShipDefinition> ships)
    {
        var maximum = (int)row["MaxSpawned"]!;
        if (row["Spawnings"] is not JArray { Count: > 0 } entries)
            throw new ArgumentException("Spawnings must contain at least one entry.");
        if (maximum < entries.Count || maximum > WorldTopology.MaxEntities)
            throw new ArgumentException($"MaxSpawned must be at least the number of spawning IDs ({entries.Count}) and at most {WorldTopology.MaxEntities}.");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var spawnings = new AgentSpawnerDefinition[entries.Count];
        var total = 0;
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = AgentSpawnerDefinition.Parse(entries[i], ships);
            if (!ids.Add(entry.SpawningId))
                throw new ArgumentException($"Duplicate SpawningId '{entry.SpawningId}'.");
            spawnings[i] = entry;
            total += entry.MaxSpawned;
        }
        return new SpawningDefinition(Text(row, "Id"), maximum, spawnings, total);
    }
}
