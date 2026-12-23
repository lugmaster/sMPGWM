using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests;

internal static class AsteroidRuntimeTestData
{
    internal static int IronAppearance(PreparedAsteroidCatalogue assets)
    {
        var field = assets.Definitions.Fields[0];
        foreach (var appearance in assets.Definitions.Appearances)
            if (appearance.AtlasId == field.AtlasId && appearance.ArchetypeId == field.ArchetypeId &&
                appearance.TypeId == "ore_iron" && appearance.FootprintCells.Count == 1)
                return appearance.CatalogueIndex;
        throw new AssertionException("Missing iron asteroid appearance.");
    }

    internal static void InstallMiningTarget(GameWorld world, Vector2 position)
    {
        using var preparation = new SynchronousAsteroidPreparation();
        var assets = Assets();
        var family = assets.Definitions.Fields[0].Families[0].FamilyIndex;
        var index = assets.Definitions.Families[family].AppearanceIndices[0];
        world.InstallAsteroids(assets, new AsteroidFieldLayout(1, 2,
            [new AsteroidFieldRecord(1, 0, position, 1) { Radius = 1500 }],
            [new AsteroidInstanceRecord(1, 1, index, position, .4f)]));
        world._Process(0);
        Assert.That(world.IsAsteroidFieldReady(1), Is.True);
    }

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
