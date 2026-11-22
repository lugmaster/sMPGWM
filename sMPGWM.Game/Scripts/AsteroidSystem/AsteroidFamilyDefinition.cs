using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed class AsteroidFamilyDefinition
{
    public int CatalogueIndex { get; }
    public string AtlasId { get; }
    public string ArchetypeId { get; }
    public string TypeId { get; }
    public IReadOnlyList<int> AppearanceIndices { get; }

    internal AsteroidFamilyDefinition(int index, string atlasId, string archetypeId, string typeId, int[] appearances)
    {
        CatalogueIndex = index;
        AtlasId = atlasId;
        ArchetypeId = archetypeId;
        TypeId = typeId;
        AppearanceIndices = Array.AsReadOnly((int[])appearances.Clone());
    }
}
