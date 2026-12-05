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
    public double Coverage { get; }
    public double ExtentScale { get; }
    public IReadOnlyList<AsteroidFieldFamily> Families { get; }
    internal AsteroidFieldDefinition(int index, string id, string atlasId, string archetypeId,
        AsteroidIntegerRange count, double coverage, double extentScale, AsteroidFieldFamily[] families)
    {
        CatalogueIndex = index; Id = id; AtlasId = atlasId; ArchetypeId = archetypeId;
        AsteroidCount = count; Coverage = coverage; ExtentScale = extentScale;
        Families = Array.AsReadOnly((AsteroidFieldFamily[])families.Clone());
    }
}
