using Godot;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.UniverseSystem;

public sealed class CelestialTextureFactoryTests
{
    [Test]
    public void TexturesRoundUpToVisibleDiameterWithoutExceedingSourceResolution()
    {
        var source = Celestial(4096);
        var planet = new UniverseBody(0, -1, 0, UniverseBodyRole.Planet, Vector2.Zero, 1024.25f,
            0, 1, 0, 0, Vector2.One * .5f, false);
        var moon = planet with { Role = UniverseBodyRole.Moon, Radius = 330.5f };
        var sun = planet with { Role = UniverseBodyRole.Sun, Radius = 2048 };
        Assert.That(CelestialTextureFactory.Resolution(planet, source), Is.EqualTo(2049), "Fractional diameter");
        Assert.That(CelestialTextureFactory.Resolution(moon, source), Is.EqualTo(661), "Odd diameter");
        Assert.That(CelestialTextureFactory.Resolution(sun, source), Is.EqualTo(4096), "Exact source size");
        Assert.That(CelestialTextureFactory.Resolution(sun, Celestial(2048)), Is.EqualTo(2048), "Source cap");
    }

    private static UniverseCelestialDefinition Celestial(int sourceResolution) => new("test", "lava", "", false,
        sourceResolution, new Dictionary<string, bool>(), Array.Empty<UniversePaletteGroup>(),
        Array.Empty<string>(), Array.Empty<UniverseBodyRole>(), Array.Empty<int>(), 1) { Name = "Test", GameType = "lava", SupportsSpaceStation = false };
}
