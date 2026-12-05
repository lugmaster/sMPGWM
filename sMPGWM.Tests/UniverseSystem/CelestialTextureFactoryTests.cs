using Godot;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.UniverseSystem;

public sealed class CelestialTextureFactoryTests
{
    [TestCase(UniverseBodyRole.Planet, 1024, 2048)]
    [TestCase(UniverseBodyRole.Planet, 1211.5f, 2423)]
    [TestCase(UniverseBodyRole.Planet, 1373.5f, 2747)]
    [TestCase(UniverseBodyRole.Moon, 279, 558)]
    [TestCase(UniverseBodyRole.Moon, 330.5f, 661)]
    [TestCase(UniverseBodyRole.Moon, 374.5f, 749)]
    public void PlanetAndMoonTexturesMatchTheirFinalDiameter(UniverseBodyRole role, float radius, int expected)
    {
        var body = new UniverseBody(0, -1, 0, role, Vector2.Zero, radius,
            0, 1, 0, 0, Vector2.One * .5f, false);

        var resolution = CelestialTextureFactory.Resolution(body, Celestial(4096));

        Assert.That(resolution, Is.EqualTo(expected));
        Assert.That(body.Radius * 2 / resolution, Is.EqualTo(1));
    }

    [TestCase(1448, 4096, 2896)]
    [TestCase(1773.5f, 4096, 3547)]
    [TestCase(2048, 4096, 4096)]
    [TestCase(1448, 8192, 2896)]
    public void SunsUseVisibleDiameterCappedBySourceResolution(float radius, int sourceResolution,
        int expected)
    {
        var body = new UniverseBody(0, -1, 0, UniverseBodyRole.Sun, Vector2.Zero, radius,
            0, 1, 0, 0, Vector2.One * .5f, true);

        Assert.That(CelestialTextureFactory.Resolution(body, Celestial(sourceResolution)), Is.EqualTo(expected));
    }

    [Test]
    public void FractionalDiameterRoundsUpToAvoidUpscalingTheBakedTexture()
    {
        var body = new UniverseBody(0, -1, 0, UniverseBodyRole.Planet, Vector2.Zero, 1024.25f,
            0, 1, 0, 0, Vector2.One * .5f, false);

        var resolution = CelestialTextureFactory.Resolution(body, Celestial(4096));

        Assert.That(resolution, Is.EqualTo(2049));
        Assert.That(body.Radius * 2 / resolution, Is.LessThan(1));
    }

    private static UniverseCelestialDefinition Celestial(int sourceResolution) => new("test", "lava", "", false,
        sourceResolution, new Dictionary<string, bool>(), Array.Empty<UniversePaletteGroup>(),
        Array.Empty<string>(), Array.Empty<UniverseBodyRole>(), Array.Empty<int>(), 1) { Name = "Test", GameType = "lava", SupportsSpaceStation = false };
}
