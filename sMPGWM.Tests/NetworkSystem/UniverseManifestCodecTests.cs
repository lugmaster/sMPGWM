using Godot;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class UniverseManifestCodecTests
{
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
        });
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
