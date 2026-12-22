using System.Buffers.Binary;
using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Tests;

public sealed class AsteroidCatalogueTests
{
    private static JObject Read(CatalogueSource source) => GameplayTestData.Read(
        source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName);

    private static Vector2I ImageSize(string resource)
    {
        var game = Path.GetFullPath(Path.Combine(GameplayTestData.DirectoryPath, "../.."));
        using var stream = File.OpenRead(Path.Combine(game, resource[6..]));
        stream.Position = 16;
        Span<byte> size = stackalloc byte[8];
        stream.ReadExactly(size);
        return new Vector2I(BinaryPrimitives.ReadInt32BigEndian(size), BinaryPrimitives.ReadInt32BigEndian(size[4..]));
    }

    [Test]
    public void CurrentCataloguesHaveExpectedMembershipAndShapes()
    {
        var catalogue = AsteroidCatalogueLoader.Load(Read, ImageSize);
        Assert.That(catalogue.Appearances.Count, Is.EqualTo(280));
        Assert.That(catalogue.Families.Count, Is.EqualTo(34));
        Assert.That(catalogue.Fields.Count, Is.EqualTo(2));
        var counts = new int[4];
        var rotations = 0;
        foreach (var appearance in catalogue.Appearances)
        {
            counts[appearance.FootprintCells.Count]++;
            if (appearance.PackingRotationDegrees != 0) rotations++;
            Assert.That(catalogue.Appearances[appearance.CatalogueIndex], Is.SameAs(appearance));
            for (var c = 0; c < appearance.FootprintCells.Count; c++)
            {
                var packed = appearance.PackedCell(c);
                Assert.That(packed.X, Is.InRange(0, appearance.Rect.Size.X / 64 - 1));
                Assert.That(packed.Y, Is.InRange(0, appearance.Rect.Size.Y / 64 - 1));
            }
        }
        Assert.That(counts, Is.EqualTo(new[] { 0, 200, 48, 32 }));
        Assert.That(rotations, Is.EqualTo(14));
        foreach (var field in catalogue.Fields)
        {
            var available = new HashSet<string>();
            foreach (var selected in field.Families)
            {
                var family = catalogue.Families[selected.FamilyIndex];
                available.Add(family.TypeId);
                Assert.That(family.AtlasId, Is.EqualTo(field.AtlasId));
                Assert.That(family.ArchetypeId, Is.EqualTo(field.ArchetypeId));
                Assert.That(family.AppearanceIndices.Count, Is.AnyOf(4, 13));
                foreach (var index in family.AppearanceIndices)
                    Assert.That(catalogue.Appearances[index].TypeId, Is.EqualTo(family.TypeId));
            }
            foreach (var type in catalogue.Types.All)
                Assert.That(available, Does.Contain(type.Id), field.Id);
        }
    }

    [Test]
    public void CatalogueOrderingPreservesChecksumsAndNumericReferences()
    {
        var original = AsteroidCatalogueLoader.Load(Read, ImageSize);
        var reordered = AsteroidCatalogueLoader.Load(source =>
        {
            var document = Read(source);
            var expected = AsteroidContentNormalization.Checksum(document);
            ReverseArrays(document);
            var first = document.First!;
            first.Remove();
            document.Add(first);
            Assert.That(AsteroidContentNormalization.Checksum(document), Is.EqualTo(expected), source.FileName);
            return document;
        }, ImageSize);
        for (var i = 0; i < original.Appearances.Count; i++)
            Assert.That(reordered.Appearances[i].Identity, Is.EqualTo(original.Appearances[i].Identity));
        for (var i = 0; i < original.Fields.Count; i++)
        {
            Assert.That(reordered.Fields[i].Id, Is.EqualTo(original.Fields[i].Id));
            Assert.That(reordered.Fields[i].Families, Is.EqualTo(original.Fields[i].Families));
        }
    }

    private static void ReverseArrays(JToken token)
    {
        if (token is JObject obj)
        {
            foreach (var property in obj.Properties())
            {
                if (property.Name is "Rect" or "FootprintCells") continue;
                ReverseArrays(property.Value);
            }
        }
        else if (token is JArray array)
        {
            var owned = new JToken[array.Count];
            for (var i = 0; i < owned.Length; i++) owned[i] = array[i];
            array.Clear();
            for (var i = owned.Length - 1; i >= 0; i--)
            {
                ReverseArrays(owned[i]);
                array.Add(owned[i]);
            }
        }
    }

    [Test]
    public void AtlasIdentifiesBrokenReferencesAndDuplicateAppearances()
    {
        RejectAtlas("unknown shared type", family => family["TypeId"] = "missing");
        RejectAtlas("Unknown image", family => family["Appearances"]![0]!["Image"] = "missing");
        RejectAtlas("duplicate AppearanceIndex", family =>
        {
            var members = (JArray)family["Appearances"]!;
            members.Add(members[0].DeepClone());
        });
    }

    [Test]
    public void PackedCellsMustBeAlignedConnectedAndExclusivelyOwned()
    {
        RejectAtlas("grid aligned", family => family["Appearances"]![0]!["Rect"]![0] = 1);
        RejectAtlas("PackingRotationDegrees", family => family["Appearances"]![0]!["PackingRotationDegrees"] = 45);
        RejectAtlas("edge adjacent", family => family["Appearances"]![0]!["FootprintCells"] = JArray.Parse("[[0,0],[1,1]]"));
        RejectAtlas("already owned", family =>
        {
            var members = family["Appearances"]!;
            members[1]!["Rect"] = members[0]!["Rect"]!.DeepClone();
        });
    }

    private static void RejectAtlas(string reason, Action<JToken> change)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => AsteroidCatalogueLoader.Load(source =>
        {
            var document = Read(source);
            if (source == AsteroidCatalogueLoader.FamilySources[0])
                change(document["Archetypes"]![0]!["Families"]![0]!);
            return document;
        }, ImageSize), reason);
        Assert.That(error!.Message, Does.Contain("asteroid_families.yml").And.Contain("asteroid_atlas_01").And.Contain(reason));
    }

    [Test]
    public void FieldsRequireKnownFamiliesAndValidPopulationLimits()
    {
        RejectField("unknown archetype", field => field["ArchetypeId"] = "green_c");
        RejectField("missing plain family", field => ((JArray)field["Families"]!).RemoveAt(0));
        RejectField("nonfinite coverage", field => field["Coverage"] = double.PositiveInfinity);
        RejectField("zero extent", field => field["ExtentScale"] = 0);
        RejectField("population limit", field => field["AsteroidCount"]!["Max"] = 4097);
        RejectField("inverted range", field => field["AsteroidCount"]!["Min"] = 301);
    }

    private static void RejectField(string reason, Action<JToken> change)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => AsteroidCatalogueLoader.Load(source =>
        {
            var document = Read(source);
            if (source == AsteroidCatalogueLoader.FieldSource) change(document["Fields"]![0]!);
            return document;
        }, ImageSize), reason);
        Assert.That(error!.Message, Does.Contain("asteroid_fields.yml").And.Contain("in_system"), reason);
    }

    [Test]
    public void DuplicateAtlasRegistrationIsRejected()
    {
        var source = AsteroidCatalogueLoader.FamilySources[0];
        var error = Assert.Throws<CatalogueLoadException>(() => AsteroidCatalogueLoader.Load(Read, ImageSize,
            new[] { source, source }));
        Assert.That(error!.Message, Does.Contain("Duplicate atlas"));
    }

    [TestCase(0, 0)]
    [TestCase(8193, 64)]
    [TestCase(8192, 8192)]
    public void MissingOrOversizedImagesAreRejectedBeforeGeometry(int width, int height)
    {
        Assert.Throws<CatalogueLoadException>(() => AsteroidCatalogueLoader.Load(Read, _ => new Vector2I(width, height)));
    }
}
