using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed class AsteroidFieldDefinition
{
    public int CatalogueIndex { get; }
    public string Id { get; }
    public string AtlasId { get; }
    public string ArchetypeId { get; }
    public AsteroidIntegerRange AsteroidCount { get; }
    public double Radius { get; }
    public double MaxPairOverlapRatio { get; }
    public double MaxTotalOverlapRatio { get; }
    public IReadOnlyList<AsteroidFieldFamily> Families { get; }

    internal AsteroidFieldDefinition(int index, string id, string atlasId, string archetypeId,
        AsteroidIntegerRange count, double radius, double pairOverlap, double totalOverlap, AsteroidFieldFamily[] families)
    {
        CatalogueIndex = index;
        Id = id;
        AtlasId = atlasId;
        ArchetypeId = archetypeId;
        AsteroidCount = count;
        Radius = radius;
        MaxPairOverlapRatio = pairOverlap;
        MaxTotalOverlapRatio = totalOverlap;
        Families = Array.AsReadOnly((AsteroidFieldFamily[])families.Clone());
    }
}
