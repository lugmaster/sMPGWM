using Godot;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class UniverseManifestCodecTests
{
    [Test]
    public void RetiredVersionAndPaddedBodyRowsAreRejected()
    {
        var source = UniverseGenerator.GenerateDefault();
        using var wire = UniverseManifestCodec.Encode(source);
        Assert.That(wire[0].AsInt32(), Is.EqualTo(3));
        var row = wire[9].AsGodotArray()[0].AsGodotArray();
        Assert.That(row.Count, Is.EqualTo(14));
        wire[0] = 2;
        Assert.That(UniverseManifestCodec.TryRead(wire, source, out _), Is.False);
        wire[0] = 3;
        row.Insert(7, source.Bodies[0].Radius);
        Assert.That(UniverseManifestCodec.TryRead(wire, source, out _), Is.False);
    }

    [Test]
    public void HostManifestRoundTripsWithScalarArrayPayload()
    {
        var source = UniverseGenerator.GenerateDefault();
        using var wire = UniverseManifestCodec.Encode(source);
        AssertScalarArray(wire);
        Assert.That(UniverseManifestCodec.TryRead(wire, source, out var restored), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(restored.Identity, Is.EqualTo(source.Identity));
            Assert.That(restored.Bounds, Is.EqualTo(source.Bounds));
            Assert.That(restored.SpawnPosition, Is.EqualTo(source.SpawnPosition));
            Assert.That(restored.Bodies, Is.EqualTo(source.Bodies));
            Assert.That(restored.Systems, Is.EqualTo(source.Systems));
            Assert.That(restored.Size, Is.EqualTo(source.Size));
            Assert.That(restored.Layout, Is.EqualTo(source.Layout));
        });
    }

    [Test, Combinatorial]
    public void HostSelectionRegeneratesMatchingDefinitionOnClient(
        [Values("small", "medium", "large")] string size,
        [Values("disk", "gaussian", "spiral", "ring")] string layout)
    {
        var source = UniverseGenerator.Generate(UniverseSizeCatalog.LoadSelection(41873, size, layout));
        using var wire = UniverseManifestCodec.Encode(source);
        AssertScalarArray(wire);
        Assert.That(UniverseManifestCodec.TryReadSelection(wire, out var restored), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(restored.Seed, Is.EqualTo(41873));
            Assert.That(restored.Size, Is.EqualTo(size));
            Assert.That(restored.Layout, Is.EqualTo(layout));
            Assert.That(restored.Identity, Is.EqualTo(source.Identity));
            Assert.That(restored.Bounds, Is.EqualTo(source.Bounds));
            Assert.That(restored.Bodies, Is.EqualTo(source.Bodies));
            Assert.That(restored.Systems, Is.EqualTo(source.Systems));
        });
    }

    [Test]
    public void InvalidOrAlteredHostSelectionIsRejected()
    {
        var source = UniverseGenerator.Generate(UniverseSizeCatalog.LoadSelection(41873, "medium", "ring"));
        using var invalid = UniverseManifestCodec.Encode(source);
        invalid[10] = "huge";
        Assert.That(UniverseManifestCodec.TryReadSelection(invalid, out _), Is.False);
        invalid[10] = "medium";
        invalid[11] = "unknown";
        Assert.That(UniverseManifestCodec.TryReadSelection(invalid, out _), Is.False);
        invalid[11] = "ring";
        invalid[2] = 9007199254740992L;
        Assert.That(UniverseManifestCodec.TryReadSelection(invalid, out _), Is.False);
        invalid[2] = 41874L;
        Assert.That(UniverseManifestCodec.TryReadSelection(invalid, out _), Is.False);
        invalid[2] = 41873L;
        invalid[10] = "small";
        Assert.That(UniverseManifestCodec.TryReadSelection(invalid, out _), Is.False);
        invalid[10] = "medium";
        invalid[11] = "disk";
        Assert.That(UniverseManifestCodec.TryReadSelection(invalid, out _), Is.False);
        invalid[11] = "ring";
        invalid[9].AsGodotArray()[0].AsGodotArray()[4] = double.NaN;
        Assert.That(UniverseManifestCodec.TryReadSelection(invalid, out _), Is.False);
    }

    [Test]
    public void NamedPresetsSharingSceneTypeKeepTheirIdentityAcrossNetworkRoundTrip()
    {
        var source = UniverseGenerator.Generate(UniverseSizeCatalog.LoadSelection(41873, "large", "disk"));
        using var wire = UniverseManifestCodec.Encode(source);
        Assert.That(UniverseManifestCodec.TryReadSelection(wire, out var restored), Is.True);
        using var context = new TestWorldContext();
        context.GameWorld.InstallUniverse(restored);
        Assert.That(context.GameWorld.Universe, Is.SameAs(restored));
        var sharedSceneBody = -1;
        var alternateOrb = -1;
        foreach (var body in source.Bodies)
        {
            var expected = source.Orbs[body.OrbIndex];
            var installed = context.GameWorld.Universe!;
            var actual = installed.Orbs[installed.Bodies[body.Id].OrbIndex];
            Assert.That(actual.Id, Is.EqualTo(expected.Id));
            Assert.That(actual.Name, Is.EqualTo(expected.Name));
            Assert.That(actual.Colors, Is.EqualTo(expected.Colors));
            for (var i = 0; i < source.Orbs.Length; i++)
            {
                var candidate = source.Orbs[i];
                if (i == body.OrbIndex || candidate.SceneType != expected.SceneType) continue;
                Assert.That(candidate.Id, Is.Not.EqualTo(expected.Id));
                Assert.That(candidate.Name, Is.Not.EqualTo(expected.Name));
                sharedSceneBody = body.Id;
                alternateOrb = i;
            }
        }
        Assert.That(sharedSceneBody, Is.GreaterThanOrEqualTo(0), "Fixture must exercise repeated scene types.");
        wire[9].AsGodotArray()[sharedSceneBody].AsGodotArray()[7] = alternateOrb;
        Assert.That(UniverseManifestCodec.TryReadSelection(wire, out _), Is.False,
            "Another preset using the same scene type cannot replace the selected orb index.");
    }

    [Test]
    public void IncompatiblePresetAndMalformedBodyAreRejected()
    {
        var source = UniverseGenerator.GenerateDefault();
        using var mismatch = UniverseManifestCodec.Encode(source);
        mismatch[1] = "other-preset";
        Assert.That(UniverseManifestCodec.TryRead(mismatch, source, out _), Is.False);
        using var invalid = UniverseManifestCodec.Encode(source);
        invalid[9].AsGodotArray()[0].AsGodotArray()[4] = double.NaN;
        Assert.That(UniverseManifestCodec.TryRead(invalid, source, out _), Is.False);
        using var parent = UniverseManifestCodec.Encode(source);
        parent[9].AsGodotArray()[1].AsGodotArray()[1] = 1;
        Assert.That(UniverseManifestCodec.TryRead(parent, source, out _), Is.False);
        using var tiny = UniverseManifestCodec.Encode(source);
        tiny[3] = float.Epsilon;
        Assert.That(UniverseManifestCodec.TryRead(tiny, source, out _), Is.False);
        using var wrongSpawn = UniverseManifestCodec.Encode(source);
        wrongSpawn[6] = source.SpawnPosition.X + 1;
        Assert.That(UniverseManifestCodec.TryRead(wrongSpawn, source, out _), Is.False);
    }

    private static void AssertScalarArray(Godot.Collections.Array values)
    {
        foreach (var value in values)
            if (value.VariantType == Variant.Type.Array) AssertScalarArray(value.AsGodotArray());
            else Assert.That(value.VariantType, Is.AnyOf(Variant.Type.Int, Variant.Type.Float, Variant.Type.String, Variant.Type.Bool));
    }
}
