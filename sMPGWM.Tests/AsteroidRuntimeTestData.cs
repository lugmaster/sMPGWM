using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Tests;

internal static class AsteroidRuntimeTestData
{
    // Wrappers borrow the globally prepared native resources and must not be disposed independently.
    internal static PreparedAsteroidCatalogue Assets(bool invalidResources = false)
    {
        var source = AsteroidPreparation.Current!;
        var catalogue = source.Definitions;
        var fields = new AsteroidFieldDefinition[catalogue.Fields.Count];
        for (var i = 0; i < fields.Length; i++)
        {
            var field = catalogue.Fields[i];
            var members = new AsteroidFieldFamily[field.Families.Count];
            for (var j = 0; j < members.Length; j++) members[j] = field.Families[j];
            fields[i] = new AsteroidFieldDefinition(i, field.Id, field.AtlasId, field.ArchetypeId,
                new AsteroidIntegerRange(1, 750), field.Coverage, field.ExtentScale, members);
        }
        var definitions = new AsteroidAppearanceDefinition[catalogue.Appearances.Count];
        var appearances = new PreparedAsteroidAppearance[source.Appearances.Count];
        var families = new AsteroidFamilyDefinition[catalogue.Families.Count];
        var types = new AsteroidTypeDefinition[catalogue.Types.All.Count];
        for (var i = 0; i < definitions.Length; i++) definitions[i] = catalogue.Appearances[i];
        for (var i = 0; i < appearances.Length; i++) appearances[i] = source.Appearances[i];
        for (var i = 0; i < families.Length; i++) families[i] = catalogue.Families[i];
        for (var i = 0; i < types.Length; i++) types[i] = invalidResources
            ? catalogue.Types.All[i] with { ResourceItemId = "missing-test-resource" } : catalogue.Types.All[i];
        var changed = new AsteroidCatalogue(new DefinitionSet<AsteroidTypeDefinition>(types, "test"), definitions, families, fields,
            catalogue.Generation with { Layers = 1 });
        return new PreparedAsteroidCatalogue(changed, appearances, source.Checksum, source.Metrics, source.AllowedContactPenetration);
    }
}
