using Godot;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class UniverseManifestCodecTests
{
    [Test]
    public void HostParallaxFactorIsInstalledAndInvalidFactorsOrResourceMismatchAreRejected()
    {
        var source = UniverseGenerator.GenerateDefault() with { ParallaxFactor = .4f };
        var local = source with { ParallaxFactor = 1 };
        using var wire = UniverseManifestCodec.Encode(source);
        Assert.That(UniverseManifestCodec.TryRead(wire, local, out var restored), Is.True);
        Assert.That(restored.ParallaxFactor, Is.EqualTo(.4f));
        Assert.That(restored.Resources.Identity, Is.EqualTo(source.Resources.Identity));
        foreach (var invalid in new[] { 0f, -.1f, 1.1f, float.NaN })
        {
            wire[12] = invalid;
            Assert.That(UniverseManifestCodec.TryRead(wire, local, out _), Is.False);
        }
        wire[12] = .4f;
        wire[13] = "different-resource-mapping";
        Assert.That(UniverseManifestCodec.TryRead(wire, local, out _), Is.False);
    }

    [Test]
    public void RetiredVersionAndPaddedBodyRowsAreRejected()
    {
        var source = UniverseGenerator.GenerateDefault();
        using var wire = UniverseManifestCodec.Encode(source);
        Assert.That(wire[0].AsInt32(), Is.EqualTo(5));
        var row = wire[9].AsGodotArray()[0].AsGodotArray();
        Assert.That(row.Count, Is.EqualTo(14));
        wire[0] = 2;
        Assert.That(UniverseManifestCodec.TryRead(wire, source, out _), Is.False);
        wire[0] = 5;
        row.Insert(7, source.Bodies[0].Radius);
        Assert.That(UniverseManifestCodec.TryRead(wire, source, out _), Is.False);
    }

    [Test]
    public void InvalidOrMismatchedSystemSizeIsRejected()
    {
        var source = UniverseGenerator.GenerateDefault();
        using var wire = UniverseManifestCodec.Encode(source);
        using var systems = wire[8].AsGodotArray();
        using var system = systems[0].AsGodotArray();
        foreach (var size in new[] { -1, 3, ((int)source.Systems[0].Size + 1) % 3 })
        {
            system[5] = size;
            Assert.That(UniverseManifestCodec.TryRead(wire, source, out _), Is.False, $"size={size}");
        }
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

    [TestCase("small", "disk")]
    [TestCase("medium", "gaussian")]
    [TestCase("large", "spiral")]
    [TestCase("small", "ring")]
    public void HostSelectionRegeneratesMatchingDefinitionOnClient(string size, string layout)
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
        var alternateCelestial = -1;
        foreach (var body in source.Bodies)
        {
            var expected = source.Celestials[body.CelestialIndex];
            var installed = context.GameWorld.Universe!;
            var actual = installed.Celestials[installed.Bodies[body.Id].CelestialIndex];
            Assert.That(actual.Id, Is.EqualTo(expected.Id));
            Assert.That(actual.Name, Is.EqualTo(expected.Name));
            Assert.That(actual.Colors, Is.EqualTo(expected.Colors));
            for (var i = 0; i < source.Celestials.Length; i++)
            {
                var candidate = source.Celestials[i];
                if (i == body.CelestialIndex || candidate.SceneType != expected.SceneType) continue;
                Assert.That(candidate.Id, Is.Not.EqualTo(expected.Id));
                Assert.That(candidate.Name, Is.Not.EqualTo(expected.Name));
                sharedSceneBody = body.Id;
                alternateCelestial = i;
            }
        }
        Assert.That(sharedSceneBody, Is.GreaterThanOrEqualTo(0), "Fixture must exercise repeated scene types.");
        wire[9].AsGodotArray()[sharedSceneBody].AsGodotArray()[7] = alternateCelestial;
        Assert.That(UniverseManifestCodec.TryReadSelection(wire, out _), Is.False,
            "Another preset using the same scene type cannot replace the selected celestial index.");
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
        {
            if (value.VariantType == Variant.Type.Array)
            {
                using var nested = value.AsGodotArray();
                AssertScalarArray(nested);
            }
            else if (value.VariantType is not (Variant.Type.Int or Variant.Type.Float or Variant.Type.String or Variant.Type.Bool))
                Assert.Fail($"Unexpected manifest field type {value.VariantType}.");
        }
    }
}
