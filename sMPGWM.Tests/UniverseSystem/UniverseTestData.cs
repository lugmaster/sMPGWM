using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.UniverseSystem;

internal static class UniverseTestData
{
    public static string ReadPreset(string size = "small")
    {
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory != null)
        {
            var data = Path.Combine(directory.FullName, "sMPGWM.Game/assets/game_data/entities/worlds");
            var universe = Path.Combine(data, "universe.yml");
            if (File.Exists(universe))
                return UniverseSizeCatalog.ComposePresetDocument(File.ReadAllText(universe),
                    File.ReadAllText(Path.Combine(data, "celestial_definitions.yml")), size);
            directory = directory.Parent;
        }
        throw new FileNotFoundException("sMPGWM.Game/assets/game_data/entities/worlds/universe.yml");
    }
}
