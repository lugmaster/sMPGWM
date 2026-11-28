using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.UniverseSystem;

[Category("Godot")]
[NonParallelizable]
public sealed class UniverseSizeRuntimeTests
{
    [TestCase("small", 5)]
    [TestCase("medium", 11)]
    [TestCase("large", 17)]
    public void DefaultStartupGenerationUsesTheConfiguredSize(string size, int systemCount)
    {
        var loader = ConfigLoader.Instance;
        var original = loader.GetValue("universe", "size");
        try
        {
            loader.SetValue("universe", "size", size);
            GameConfig.Load();
            Assert.That(GameConfig.UniverseSize, Is.EqualTo(size));
            var selected = UniversePreset.LoadDefault();
            var generated = UniverseGenerator.GenerateDefault();
            Assert.That(generated.Identity, Is.EqualTo(selected.Identity));
            Assert.That(generated.Systems, Has.Length.EqualTo(systemCount));
            Assert.That(generated.SpawnBodyId, Is.InRange(0, generated.Bodies.Length - 1));
            Assert.That(generated.SpawnPosition, Is.EqualTo(generated.Bodies[generated.SpawnBodyId].Position));
        }
        finally
        {
            loader.SetValue("universe", "size", original);
            GameConfig.Load();
        }
    }
}
