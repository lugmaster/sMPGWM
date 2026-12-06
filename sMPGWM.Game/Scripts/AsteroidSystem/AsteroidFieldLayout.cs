using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed class AsteroidFieldLayout
{
    public ulong Seed { get; }
    public long NextInstanceId { get; }
    public IReadOnlyList<AsteroidFieldRecord> Fields { get; }
    public IReadOnlyList<AsteroidInstanceRecord> Instances { get; }
    public IReadOnlyList<AsteroidFieldArrangement> Arrangements { get; }

    internal static AsteroidFieldLayout FromBaseline(AsteroidBaseline baseline, long nextInstanceId) =>
        new(baseline, nextInstanceId);

    private AsteroidFieldLayout(AsteroidBaseline baseline, long nextInstanceId)
    {
        Seed = 0;
        NextInstanceId = nextInstanceId;
        Fields = baseline.Fields;
        Instances = baseline.Instances;
        Arrangements = Array.Empty<AsteroidFieldArrangement>();
    }

    internal AsteroidFieldLayout(ulong seed, long nextInstanceId, AsteroidFieldRecord[] fields, AsteroidInstanceRecord[] instances,
        AsteroidFieldArrangement[]? arrangements = null)
    {
        Seed = seed;
        Arrangements = Array.AsReadOnly(arrangements ?? Array.Empty<AsteroidFieldArrangement>());
        NextInstanceId = nextInstanceId;
        Fields = Array.AsReadOnly((AsteroidFieldRecord[])fields.Clone());
        Instances = Array.AsReadOnly((AsteroidInstanceRecord[])instances.Clone());
    }
}
