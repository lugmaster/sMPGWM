using Godot;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class UniverseWorldTests
{
    [Test]
    public void CaptureAndRestoreRetainCanonicalUniverse()
    {
        var source = new GameWorld { AuthoritativeItems = true };
        var restored = new GameWorld { AuthoritativeItems = true };
        try
        {
            var universe = UniverseGenerator.GenerateDefault();
            source.InstallUniverse(universe);
            var saved = source.CaptureState(0, 0);
            restored.RestoreState(saved);
            Assert.Multiple(() =>
            {
                Assert.That(restored.Universe, Is.SameAs(universe));
                Assert.That(restored.CaptureState(1, 0).Universe, Is.SameAs(universe));
                Assert.Throws<InvalidOperationException>(() => restored.InstallUniverse(universe with { Identity = "different" }));
            });
            restored.Clear();
            Assert.That(restored.Universe, Is.Null);
            Assert.That(restored.UniverseChunks.ActiveChunks, Is.Empty);
        }
        finally { source.Free(); restored.Free(); }
    }
}
