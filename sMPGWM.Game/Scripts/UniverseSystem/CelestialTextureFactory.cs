namespace sMPGWM.Scripts.UniverseSystem;

public static class CelestialTextureFactory
{
    public static int Resolution(UniverseBody body) => body.Role == UniverseBodyRole.Sun ? 1024 : 512;
}
