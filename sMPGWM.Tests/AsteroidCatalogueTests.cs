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
        var bytes = File.ReadAllBytes(Path.Combine(game, resource[6..]));
        return new Vector2I(BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4)),
            BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20, 4)));
    }

    [Test]
    public void CurrentCataloguesHaveExpectedMembershipAndShapes()
    {
        var catalogue = AsteroidCatalogueLoader.Load(Read, ImageSize);
        Assert.That(catalogue.Appearances.Count, Is.EqualTo(208));
        Assert.That(catalogue.Families.Count, Is.EqualTo(16));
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
        Assert.That(counts, Is.EqualTo(new[] { 0, 128, 48, 32 }));
        Assert.That(rotations, Is.EqualTo(14));
        foreach (var field in catalogue.Fields)
            foreach (var selected in field.Families)
            {
                var family = catalogue.Families[selected.FamilyIndex];
                Assert.That(family.AtlasId, Is.EqualTo(field.AtlasId));
                Assert.That(family.ArchetypeId, Is.EqualTo(field.ArchetypeId));
                Assert.That(family.AppearanceIndices.Count, Is.EqualTo(13));
                foreach (var index in family.AppearanceIndices)
                    Assert.That(catalogue.Appearances[index].TypeId, Is.EqualTo(family.TypeId));
            }
    }

    [Test]
    public void ArrayOrderDoesNotChangeNumericReferences()
    {
        var original = AsteroidCatalogueLoader.Load(Read, ImageSize);
        var reordered = AsteroidCatalogueLoader.Load(source =>
        {
            var document = Read(source);
            ReverseArrays(document);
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
                if (property.Name is "rect" or "footprint_cells") continue;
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
    public void DefinitionChecksumIgnoresPropertyAndIdentityArrayOrder()
    {
        foreach (var source in new[] { AsteroidTypeLoader.Source, AsteroidCatalogueLoader.FamilySources[0], AsteroidCatalogueLoader.FieldSource })
        {
            var document = Read(source);
            var expected = AsteroidContentNormalization.Checksum(document);
            ReverseArrays(document);
            var first = document.First!;
            first.Remove();
            document.Add(first);
            Assert.That(AsteroidContentNormalization.Checksum(document), Is.EqualTo(expected));
        }
    }

    [TestCase("duplicate_archetype")]
    [TestCase("duplicate_family")]
    [TestCase("duplicate_appearance")]
    [TestCase("missing_type")]
    [TestCase("missing_image")]
    [TestCase("overlapping_cells")]
    [TestCase("misaligned_rect")]
    [TestCase("out_of_bounds")]
    [TestCase("invalid_rotation")]
    [TestCase("disconnected_cells")]
    [TestCase("duplicate_cells")]
    [TestCase("unnormalized_cells")]
    public void InvalidAtlasReportsSourceAndIdentity(string mutation)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => AsteroidCatalogueLoader.Load(source =>
        {
            var document = Read(source);
            if (source != AsteroidCatalogueLoader.FamilySources[0]) return document;
            var archetypes = (JArray)document["archetypes"]!;
            var families = (JArray)archetypes[0]["families"]!;
            var members = (JArray)families[0]["appearances"]!;
            var member = members[0];
            switch (mutation)
            {
                case "duplicate_archetype": archetypes.Add(archetypes[0].DeepClone()); break;
                case "duplicate_family": families.Add(families[0].DeepClone()); break;
                case "duplicate_appearance": members.Add(member.DeepClone()); break;
                case "missing_type": families[0]["type_id"] = "missing"; break;
                case "missing_image": member["image"] = "missing"; break;
                case "overlapping_cells": members[1]["rect"] = member["rect"]!.DeepClone(); break;
                case "misaligned_rect": member["rect"]![0] = 1; break;
                case "out_of_bounds": member["rect"]![0] = 8192; break;
                case "invalid_rotation": member["packing_rotation_degrees"] = 45; break;
                case "disconnected_cells": member["footprint_cells"] = JArray.Parse("[[0,0],[1,1]]"); break;
                case "duplicate_cells": member["footprint_cells"] = JArray.Parse("[[0,0],[0,0]]"); break;
                case "unnormalized_cells": member["footprint_cells"] = JArray.Parse("[[1,0]]"); break;
            }
            return document;
        }, ImageSize));
        Assert.That(error!.Message, Does.Contain("asteroid_families.yml").And.Contain("asteroid_atlas_01"));
    }

    [TestCase("unknown_archetype")]
    [TestCase("missing_plain")]
    [TestCase("duplicate_family")]
    [TestCase("negative_weight")]
    [TestCase("infinite_weight")]
    [TestCase("infinite_radius")]
    [TestCase("reversed_overlap")]
    [TestCase("population_limit")]
    [TestCase("reversed_count")]
    public void InvalidFieldReportsPreset(string mutation)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => AsteroidCatalogueLoader.Load(source =>
        {
            var document = Read(source);
            if (source != AsteroidCatalogueLoader.FieldSource) return document;
            var field = document["fields"]![0]!;
            var families = (JArray)field["families"]!;
            switch (mutation)
            {
                case "unknown_archetype": field["archetype_id"] = "green_c"; break;
                case "missing_plain": families.RemoveAt(0); break;
                case "duplicate_family": families.Add(families[0].DeepClone()); break;
                case "negative_weight": families[0]["weight"] = -1; break;
                case "infinite_weight": families[0]["weight"] = double.PositiveInfinity; break;
                case "infinite_radius": field["placement"]!["radius"] = double.PositiveInfinity; break;
                case "reversed_overlap": field["placement"]!["max_pair_overlap_ratio"] = 0.9; break;
                case "population_limit": field["asteroid_count"]!["max"] = 257; break;
                case "reversed_count": field["asteroid_count"]!["min"] = 33; break;
            }
            return document;
        }, ImageSize));
        Assert.That(error!.Message, Does.Contain("asteroid_field.yml").And.Contain("development_resources"));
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
