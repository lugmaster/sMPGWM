using System;
using System.Collections.Generic;
using Vector2 = Godot.Vector2;

namespace sMPGWM.Scripts.UniverseSystem;

public static class UniverseGenerator
{
    public const int VariantCount = 9;
    private static readonly double[] Radii = { 1024, 1211.5, 1373.5 };
    private static readonly double[] SunRadii = { 1448, 1773.5, 2048 };
    private const double MoonToPlanetRadiusRatio = 1737.4 / 6371;
    private const double OrbitalSpacingMultiplier = 2.5;
    private const double MinimumOrbitalGap = 1;

    public static UniverseManifest GenerateDefault(Action<string>? status = null)
    {
        status?.Invoke("Universe: loading celestial definitions and resource rules");
        return Generate(UniversePreset.LoadDefault(), status);
    }

    public static UniverseManifest Generate(UniversePreset preset, Action<string>? status = null)
    {
        ArgumentNullException.ThrowIfNull(preset);
        status?.Invoke("Universe: generating stars, planets and moons");
        var random = new UniverseRandom(preset.LayoutSeed);
        var bodies = new List<Body>();
        var systems = new List<SystemData>();
        var selector = new UniverseCelestialSelector(preset);
        var sizes = new List<int>();
        for (var size = SunRadii.Length - 1; size >= 0; size--)
        {
            var count = random.Range(preset.Systems[size]);
            for (var i = 0; i < count; i++) sizes.Add(size);
        }
        for (var i = 0; i < sizes.Count; i++)
        {
            var usage = new int[preset.Celestials.Length];
            var sun = AddBody(UniverseBodyRole.Sun, sizes[i], 0, 0, -1, i, usage);
            var radius = bodies[sun].Radius * OrbitalSpacingMultiplier;
            var orbit = 0d;
            var previousExtent = bodies[sun].Radius * OrbitalSpacingMultiplier;
            var count = random.Range(preset.Planets);
            var normalSizeCount = 0;
            foreach (var allowedSize in preset.Sizes)
                if (allowedSize <= sizes[i]) normalSizeCount++;
            if (normalSizeCount == 0)
                throw new ArgumentException("Each system requires an allowed planet size no larger than its sun.");
            var requiredGameType = preset.RequiredPlanetGameTypes[sizes[i]];
            var requiredSizes = new List<int>();
            if (requiredGameType.Length > 0)
                foreach (var allowedSize in preset.Sizes)
                {
                    if (allowedSize > sizes[i]) continue;
                    foreach (var definition in preset.Celestials)
                        if (definition.GameType == requiredGameType && Array.IndexOf(definition.Roles, UniverseBodyRole.Planet) >= 0 &&
                            Array.IndexOf(definition.Sizes, allowedSize) >= 0)
                        { requiredSizes.Add(allowedSize); break; }
                }
            var largerRemaining = Array.IndexOf(preset.Sizes, sizes[i] + 1) >= 0 ? count * 3 / 10 : 0;
            for (var n = 0; n < count; n++)
            {
                var required = n == 0 && requiredGameType.Length > 0;
                var larger = !required && largerRemaining > 0 && random.Next(count - n) < largerRemaining;
                var size = required ? requiredSizes[random.Next(requiredSizes.Count)]
                    : larger ? sizes[i] + 1 : preset.Sizes[random.Next(normalSizeCount)];
                if (larger) largerRemaining--;
                var moonCount = random.Range(preset.Moons[size]);
                var moonRadius = Math.Round(Radii[size] * 2 * MoonToPlanetRadiusRatio) / 2;
                var firstMoonOrbit = Math.Ceiling((Radii[size] + moonRadius + MinimumOrbitalGap) * OrbitalSpacingMultiplier);
                var moonOrbitStep = Math.Ceiling((2 * moonRadius + MinimumOrbitalGap) * OrbitalSpacingMultiplier);
                var extent = moonCount == 0 ? Radii[size] * OrbitalSpacingMultiplier
                    : firstMoonOrbit + (moonCount - 1) * moonOrbitStep + moonRadius * OrbitalSpacingMultiplier;
                orbit += Math.Ceiling(previousExtent + extent + MinimumOrbitalGap * OrbitalSpacingMultiplier);
                var angle = random.NextDouble() * Math.Tau;
                var x = orbit * Math.Cos(angle);
                var y = orbit * Math.Sin(angle);
                var planet = AddBody(UniverseBodyRole.Planet, size, x, y, sun, i, usage);
                radius = Math.Max(radius, orbit + extent);
                var moonUsage = new int[preset.Celestials.Length];
                for (var m = 0; m < moonCount; m++)
                {
                    var a = random.NextDouble() * Math.Tau;
                    var r = firstMoonOrbit + moonOrbitStep * m;
                    AddBody(UniverseBodyRole.Moon, size, x + r * Math.Cos(a), y + r * Math.Sin(a), planet, i, moonUsage);
                }
                previousExtent = extent;
            }
            systems.Add(new SystemData { Sun = sun, Radius = radius });
        }
        var radii = new double[systems.Count];
        for (var i = 0; i < radii.Length; i++) radii[i] = systems[i].Radius;
        status?.Invoke("Universe: placing star systems");
        var positions = UniverseSystemPacker.Pack(radii, preset.Layout, random);
        var left = double.PositiveInfinity;
        var top = double.PositiveInfinity;
        var right = double.NegativeInfinity;
        var bottom = double.NegativeInfinity;
        for (var i = 0; i < systems.Count; i++)
        {
            var system = systems[i];
            var position = positions[i];
            left = Math.Min(left, position.X - system.Radius - preset.Margin);
            top = Math.Min(top, position.Y - system.Radius - preset.Margin);
            right = Math.Max(right, position.X + system.Radius + preset.Margin);
            bottom = Math.Max(bottom, position.Y + system.Radius + preset.Margin);
        }
        var bounds = new Vector2((float)(right - left), (float)(bottom - top));
        status?.Invoke("Universe: assigning celestial positions, lighting and spawn location");
        var result = new UniverseBody[bodies.Count];
        var spawnBody = -1;
        var spawnDistance = double.PositiveInfinity;
        for (var i = 0; i < bodies.Count; i++)
        {
            var body = bodies[i];
            var system = systems[body.System];
            var position = positions[body.System];
            var x = body.X + position.X - left;
            var y = body.Y + position.Y - top;
            var rotation = 0d;
            var light = new Vector2(0.5f, 0.5f);
            if (body.Role != UniverseBodyRole.Sun)
            {
                var sun = bodies[system.Sun];
                var dx = sun.X - body.X;
                var dy = sun.Y - body.Y;
                var length = Math.Sqrt(dx * dx + dy * dy);
                rotation = Math.Atan2(dy, dx);
                light = new Vector2((float)(0.5 + 0.5 * dx / length), (float)(0.5 + 0.5 * dy / length));
            }
            result[i] = new UniverseBody(i, body.Parent, body.System, body.Role, new Vector2((float)x, (float)y),
                (float)body.Radius, body.Celestial, body.SurfaceSeed, body.Frame,
                (float)rotation, light, body.Role == UniverseBodyRole.Sun);
            var distance = x * x + (bounds.Y - y) * (bounds.Y - y);
            if (body.Role == UniverseBodyRole.Planet && distance < spawnDistance) { spawnDistance = distance; spawnBody = i; }
        }
        if (spawnBody < 0) throw new InvalidOperationException("Generated universe has no spawn planet.");
        var systemResult = new UniverseSystemDefinition[systems.Count];
        for (var i = 0; i < systemResult.Length; i++)
        {
            var s = systems[i];
            systemResult[i] = new UniverseSystemDefinition(i, s.Sun, new Vector2((float)(positions[i].X - left), (float)(positions[i].Y - top)), (float)s.Radius, (UniverseSystemSize)sizes[i]);
        }
        return new UniverseManifest(preset.Seed, preset.Identity, bounds, result[spawnBody].Position, spawnBody, result, systemResult, preset.Celestials)
            { Size = preset.Size, Layout = preset.Layout, Resources = preset.Resources };

        int AddBody(UniverseBodyRole role, int size, double x, double y, int parent, int system, int[] usage)
        {
            var id = bodies.Count;
            var avoid = role == UniverseBodyRole.Moon ? bodies[parent].Celestial : -1;
            // Reserve the first planet before generating its moons and visual variants.
            var requiredGameType = role == UniverseBodyRole.Planet && id == parent + 1
                ? preset.RequiredPlanetGameTypes[sizes[system]] : "";
            var celestial = selector.Select(role, size, id, usage, avoid, requiredGameType);
            var coreRadius = role switch
            {
                UniverseBodyRole.Sun => SunRadii[size],
                UniverseBodyRole.Moon => Math.Round(bodies[parent].Radius * 2 * MoonToPlanetRadiusRatio) / 2,
                _ => Radii[size]
            };
            var frame = selector.SelectFrame(celestial, id);
            var surfaceSeed = selector.SurfaceSeed(celestial);
            bodies.Add(new Body { Parent = parent, System = system, Role = role, X = x, Y = y, Radius = coreRadius,
                Celestial = celestial, SurfaceSeed = surfaceSeed, Frame = frame });
            return id;
        }
    }

    private sealed class Body
    {
        public int Parent, System, Celestial, SurfaceSeed, Frame;
        public UniverseBodyRole Role;
        public double X, Y, Radius;
    }

    private sealed class SystemData
    {
        public int Sun;
        public double Radius;
    }
}
