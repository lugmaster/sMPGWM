using sMPGWM.Scripts.GameConfigSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class DevelopmentResourceFixtureConfigTests
{
    [Test]
    public void SeedOverrideDoesNotChangePeerCompatibility()
    {
        var loader = ConfigLoader.Instance;
        var previous = loader.GetValue("general", "dev_resource_fixture_seed");
        try
        {
            var before = loader.CaptureValues();
            loader.SetValue("general", "dev_resource_fixture_seed", "18446744073709551615");
            var after = loader.CaptureValues();
            Assert.That(after.Count, Is.EqualTo(before.Count));
            foreach (var pair in before) Assert.That(after[pair.Key], Is.EqualTo(pair.Value));
        }
        finally { loader.SetValue("general", "dev_resource_fixture_seed", previous); }
    }
}
