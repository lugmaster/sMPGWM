using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed class AsteroidFieldLayout
{
    public ulong Seed { get; }
    public long NextInstanceId { get; }
    public IReadOnlyList<AsteroidFieldRecord> Fields { get; }
    public IReadOnlyList<AsteroidInstanceRecord> Instances { get; }

    internal AsteroidFieldLayout(ulong seed, long nextInstanceId, AsteroidFieldRecord[] fields, AsteroidInstanceRecord[] instances)
    {
        Seed = seed;
        NextInstanceId = nextInstanceId;
        Fields = Array.AsReadOnly((AsteroidFieldRecord[])fields.Clone());
        Instances = Array.AsReadOnly((AsteroidInstanceRecord[])instances.Clone());
    }
}
