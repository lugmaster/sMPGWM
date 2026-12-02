using System;

namespace sMPGWM.Scripts.UniverseSystem;

public static class CelestialTextureFactory
{
    public static int Resolution(UniverseBody body, UniverseCelestialDefinition celestial) =>
        Math.Min(celestial.SourceResolution, (int)MathF.Ceiling(body.Radius * 2));
}
