using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GameFlowSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class CelestialParallaxConfigTests
{
    [Test]
    public void HostOwnedParallaxIsExcludedFromCompatibilityWhileOtherUniverseSettingsRemain()
    {
        var loader = ConfigLoader.Instance;
        var factor = loader.GetValue("universe", "celestial_parallax_factor");
        var originalSize = loader.GetValue("universe", "size");
        try
        {
            var beforeValues = loader.CaptureValues();
            var before = ChecksumGenerator.Compute(beforeValues);
            loader.SetValue("universe", "celestial_parallax_factor", factor.AsDouble() == 100 ? 40 : 100);
            var afterValues = loader.CaptureValues();
            Assert.That(afterValues.Count, Is.EqualTo(beforeValues.Count));
            foreach (var pair in beforeValues) Assert.That(afterValues[pair.Key], Is.EqualTo(pair.Value), pair.Key);
            Assert.That(ChecksumGenerator.Compute(afterValues), Is.EqualTo(before));
            loader.SetValue("universe", "size", originalSize.AsString() == "large" ? "small" : "large");
            Assert.That(ChecksumGenerator.Compute(loader.CaptureValues()), Is.Not.EqualTo(before));
        }
        finally
        {
            loader.SetValue("universe", "celestial_parallax_factor", factor);
            loader.SetValue("universe", "size", originalSize);
        }
    }
}
