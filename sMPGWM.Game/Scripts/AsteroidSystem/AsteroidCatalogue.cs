using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed class AsteroidCatalogue
{
    public DefinitionSet<AsteroidTypeDefinition> Types { get; }
    public IReadOnlyList<AsteroidAppearanceDefinition> Appearances { get; }
    public IReadOnlyList<AsteroidFamilyDefinition> Families { get; }
    public IReadOnlyList<AsteroidFieldDefinition> Fields { get; }
    public AsteroidGenerationDefinition Generation { get; }

    internal AsteroidCatalogue(DefinitionSet<AsteroidTypeDefinition> types, AsteroidAppearanceDefinition[] appearances,
        AsteroidFamilyDefinition[] families, AsteroidFieldDefinition[] fields, AsteroidGenerationDefinition generation)
    {
        Types = types;
        Generation = generation;
        Appearances = Array.AsReadOnly((AsteroidAppearanceDefinition[])appearances.Clone());
        Families = Array.AsReadOnly((AsteroidFamilyDefinition[])families.Clone());
        Fields = Array.AsReadOnly((AsteroidFieldDefinition[])fields.Clone());
    }
}
