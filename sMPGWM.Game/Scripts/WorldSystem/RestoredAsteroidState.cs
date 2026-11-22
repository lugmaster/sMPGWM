using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Scripts.WorldSystem;

public sealed class RestoredAsteroidState
{
    public const int Version = 2;
    public string ContentChecksum { get; }
    public AsteroidFieldLayout Layout { get; }
    public IReadOnlyList<AsteroidMiningSnapshot> Mining { get; }
    internal IReadOnlyDictionary<long, AsteroidMiningState> MiningById { get; }

    public RestoredAsteroidState(string contentChecksum, AsteroidFieldLayout layout, IReadOnlyList<AsteroidMiningSnapshot>? mining = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (string.IsNullOrWhiteSpace(contentChecksum) || layout.NextInstanceId <= 0 || layout.NextInstanceId == long.MaxValue)
            throw new ArgumentException("Invalid restored asteroid content or next instance identity.");
        foreach (var instance in layout.Instances)
            if (instance == null || instance.InstanceId >= layout.NextInstanceId)
                throw new ArgumentException("Restored asteroid instance identities would be reused.");
        ContentChecksum = contentChecksum;
        Layout = layout;
        var snapshots = new AsteroidMiningSnapshot[mining?.Count ?? 0];
        var byId = new Dictionary<long, AsteroidMiningState>();
        if (mining != null)
        {
            if (mining.Count != layout.Instances.Count) throw new ArgumentException("Incomplete restored asteroid mining state.");
            for (var i = 0; i < mining.Count; i++)
            {
                snapshots[i] = mining[i];
                byId.Add(mining[i].Id, new(mining[i]));
            }
            foreach (var instance in layout.Instances)
                if (!byId.ContainsKey(instance.InstanceId)) throw new ArgumentException("Unknown restored asteroid mining identity.");
        }
        Mining = Array.AsReadOnly(snapshots);
        MiningById = byId;
    }
}
