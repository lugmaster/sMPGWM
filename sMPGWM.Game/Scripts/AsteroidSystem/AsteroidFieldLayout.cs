using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed class AsteroidFieldLayout
{
    public ulong Seed { get; }
    public long NextInstanceId { get; }
    public IReadOnlyList<AsteroidFieldRecord> Fields { get; }
    public IReadOnlyList<AsteroidInstanceRecord> Instances { get; }
    public IReadOnlyList<AsteroidFieldArrangementBank> ArrangementBanks { get; }

    internal static AsteroidFieldLayout FromBaseline(AsteroidBaseline baseline, long nextInstanceId) =>
        new(baseline, nextInstanceId);

    private AsteroidFieldLayout(AsteroidBaseline baseline, long nextInstanceId)
    {
        Seed = 0;
        NextInstanceId = nextInstanceId;
        Fields = baseline.Fields;
        Instances = baseline.Instances;
        ArrangementBanks = Array.Empty<AsteroidFieldArrangementBank>();
    }

    internal AsteroidFieldLayout(ulong seed, long nextInstanceId, AsteroidFieldRecord[] fields, AsteroidInstanceRecord[] instances,
        AsteroidFieldArrangementBank[]? arrangementBanks = null)
    {
        Seed = seed;
        ArrangementBanks = Array.AsReadOnly(arrangementBanks ?? Array.Empty<AsteroidFieldArrangementBank>());
        NextInstanceId = nextInstanceId;
        Fields = Array.AsReadOnly((AsteroidFieldRecord[])fields.Clone());
        Instances = Array.AsReadOnly((AsteroidInstanceRecord[])instances.Clone());
    }
}
