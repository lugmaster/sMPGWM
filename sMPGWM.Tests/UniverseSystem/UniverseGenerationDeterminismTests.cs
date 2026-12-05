using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.UniverseSystem;

public sealed class UniverseGenerationDeterminismTests
{
    // Captured before extracting selection and packing; excludes content compatibility identity.
    [TestCase("disk", 1729, false, "88CDDF642A41B3AA0B90EF04A0B3ADB10BD5EE4629F155F93C7CF07F4CFD62AA")]
    [TestCase("gaussian", -4821, true, "A9A862119379703BB50C3B0EBB7F9F0C14BBF7E15DDED729D7C7A1032702E7C5")]
    [TestCase("spiral", 0, true, "6C3465D4CD9C1401374B03A87E293FB66C1EBA2F03F58B9BBFF0109C1F540FD5")]
    [TestCase("ring", 9001, false, "278ABA31CC39707D40C4FC6965124718925AE95A2FCEE406D11CC0061C035E31")]
    public void SeedPreservesLayoutAndCelestialSelection(string layout, long seed, bool weighted, string expected)
    {
        var parsed = YamlParser.ParseToken(UniverseTestData.ReadPreset(), "generation-regression");
        var document = (JObject)parsed.Value!;
        document["Layout"] = layout;
        document["Seed"] = seed;
        if (weighted)
        {
            var weight = 1;
            foreach (JObject celestial in (JArray)document["Celestials"]!) celestial["Weight"] = weight++;
        }
        var manifest = UniverseGenerator.Generate(UniversePreset.Parse(document.ToString()));
        using var buffer = new MemoryStream();
        using (var writer = new BinaryWriter(buffer, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(manifest.Bounds.X);
            writer.Write(manifest.Bounds.Y);
            writer.Write(manifest.SpawnBodyId);
            writer.Write(manifest.SpawnPosition.X);
            writer.Write(manifest.SpawnPosition.Y);
            writer.Write(manifest.Systems.Length);
            foreach (var system in manifest.Systems)
            {
                writer.Write(system.Id);
                writer.Write(system.SunId);
                writer.Write(system.Position.X);
                writer.Write(system.Position.Y);
                writer.Write(system.Radius);
                writer.Write((int)system.Size);
            }
            writer.Write(manifest.Bodies.Length);
            foreach (var body in manifest.Bodies)
            {
                writer.Write(body.Id);
                writer.Write(body.ParentId);
                writer.Write(body.SystemId);
                writer.Write((int)body.Role);
                writer.Write(body.Position.X);
                writer.Write(body.Position.Y);
                writer.Write(body.Radius);
                writer.Write(body.CelestialIndex);
                writer.Write(body.SurfaceSeed);
                writer.Write(body.FrameIndex);
                writer.Write(body.Rotation);
                writer.Write(body.LightOrigin.X);
                writer.Write(body.LightOrigin.Y);
                writer.Write(body.FullLight);
            }
        }
        var actual = Convert.ToHexString(SHA256.HashData(buffer.ToArray()));
        Assert.That(actual, Is.EqualTo(expected));
    }
}
