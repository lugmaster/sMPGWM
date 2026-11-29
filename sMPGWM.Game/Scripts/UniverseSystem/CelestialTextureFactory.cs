using System;

namespace sMPGWM.Scripts.UniverseSystem;

public static class CelestialTextureFactory
{
    public static int Resolution(UniverseBody body, UniverseOrbDefinition orb) =>
        Math.Min(orb.SourceResolution, (int)MathF.Ceiling(body.Radius * 2));
}
