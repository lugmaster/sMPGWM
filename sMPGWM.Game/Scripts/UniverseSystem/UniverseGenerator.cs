using System;
using System.Collections.Generic;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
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
    private const double SystemGap = 16;

    public static UniverseManifest GenerateDefault() => Generate(UniversePreset.LoadDefault());

    public static UniverseManifest Generate(UniversePreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        var random = new UniverseRandom(preset.LayoutSeed);
        var bodies = new List<Body>();
        var systems = new List<SystemData>();
        var frameUsage = new int[preset.Celestials.Length][];
        for (var i = 0; i < frameUsage.Length; i++) frameUsage[i] = new int[VariantCount];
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
            systems.Add(new SystemData { Id = i, Sun = sun, Radius = radius });
        }
        PlaceSystems(systems, preset.Layout, random);
        var left = double.PositiveInfinity;
        var top = double.PositiveInfinity;
        var right = double.NegativeInfinity;
        var bottom = double.NegativeInfinity;
        foreach (var system in systems)
        {
            left = Math.Min(left, system.X - system.Radius - preset.Margin);
            top = Math.Min(top, system.Y - system.Radius - preset.Margin);
            right = Math.Max(right, system.X + system.Radius + preset.Margin);
            bottom = Math.Max(bottom, system.Y + system.Radius + preset.Margin);
        }
        var bounds = new Vector2((float)(right - left), (float)(bottom - top));
        var result = new UniverseBody[bodies.Count];
        var spawnBody = -1;
        var spawnDistance = double.PositiveInfinity;
        for (var i = 0; i < bodies.Count; i++)
        {
            var body = bodies[i];
            var system = systems[body.System];
            var x = body.X + system.X - left;
            var y = body.Y + system.Y - top;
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
            systemResult[i] = new UniverseSystemDefinition(i, s.Sun, new Vector2((float)(s.X - left), (float)(s.Y - top)), (float)s.Radius, (UniverseSystemSize)sizes[i]);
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
            var celestial = SelectCelestial(preset, role, size, id, usage, avoid, requiredGameType);
            var definition = preset.Celestials[celestial];
            var coreRadius = role switch
            {
                UniverseBodyRole.Sun => SunRadii[size],
                UniverseBodyRole.Moon => Math.Round(bodies[parent].Radius * 2 * MoonToPlanetRadiusRatio) / 2,
                _ => Radii[size]
            };
            var counts = frameUsage[celestial];
            var least = int.MaxValue;
            foreach (var count in counts) least = Math.Min(least, count);
            var frames = new List<int>(VariantCount);
            for (var f = 0; f < counts.Length; f++) if (counts[f] == least) frames.Add(f);
            var frame = frames[(int)Choice(frames.Count, "static-variant-v1", preset.Seed, definition.Id, id)];
            counts[frame]++;
            var surfaceSeed = (int)(Digest(new object[] { "world-preset-sha256-v3", preset.Seed, definition.Id }) % int.MaxValue) + 1;
            bodies.Add(new Body { Parent = parent, System = system, Role = role, X = x, Y = y, Radius = coreRadius,
                Celestial = celestial, SurfaceSeed = surfaceSeed, Frame = frame });
            return id;
        }
    }

    private static int SelectCelestial(UniversePreset preset, UniverseBodyRole role, int size, int body, int[] usage, int avoid, string requiredGameType)
    {
        var eligible = new List<int>();
        for (var i = 0; i < preset.Celestials.Length; i++)
            if ((requiredGameType.Length == 0 || preset.Celestials[i].GameType == requiredGameType) && Array.IndexOf(preset.Celestials[i].Roles, role) >= 0 && Array.IndexOf(preset.Celestials[i].Sizes, size) >= 0) eligible.Add(i);
        if (eligible.Count == 0) throw new ArgumentException($"No eligible celestial for {role}, size {size}.");
        if (eligible.Count > 1 && avoid >= 0) eligible.Remove(avoid);
        var equalWeights = true;
        var firstWeight = preset.Celestials[eligible[0]].Weight;
        var total = 0d;
        foreach (var index in eligible)
        {
            var weight = preset.Celestials[index].Weight;
            equalWeights &= weight == firstWeight;
            total += weight;
        }
        int selected;
        if (equalWeights)
        {
            var least = int.MaxValue;
            foreach (var index in eligible) least = Math.Min(least, usage[index]);
            var pool = new List<int>();
            foreach (var index in eligible) if (usage[index] == least) pool.Add(index);
            selected = pool[(int)Choice(pool.Count, "scoped-exhaustion-sha256-v1", "preset", preset.Seed, 0, body)];
        }
        else
        {
            var remaining = (double)Choice(9007199254740992L, "weighted-preset-sha256-v1", preset.Seed, body) / 9007199254740992d * total;
            selected = eligible[^1];
            foreach (var index in eligible)
            {
                if (remaining < preset.Celestials[index].Weight) { selected = index; break; }
                remaining -= preset.Celestials[index].Weight;
            }
        }
        usage[selected]++;
        return selected;
    }

    private static BigInteger Digest(object[] value) => new(SHA256.HashData(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(value))), isUnsigned: true, isBigEndian: true);

    private static long Choice(long count, params object[] key)
    {
        var limit = (BigInteger.One << 256) - (BigInteger.One << 256) % count;
        var input = new object[key.Length + 2];
        input[0] = "choice-sha256-v1";
        Array.Copy(key, 0, input, 1, key.Length);
        for (var counter = 0; ; counter++)
        {
            input[^1] = counter;
            var value = Digest(input);
            if (value < limit) return (long)(value % count);
        }
    }

    private static void PlaceSystems(List<SystemData> systems, string layout, UniverseRandom random)
    {
        var count = systems.Count;
        var targets = new (double X, double Y)[count];
        var centerX = 0d;
        var centerY = 0d;
        for (var i = 0; i < count; i++)
        {
            var t = i * Math.PI * (3 - Math.Sqrt(5));
            var r = Math.Sqrt(i + 0.5);
            if (layout == "spiral") { r = 1 + i * 0.4; t = i * 0.8; }
            else if (layout == "ring") { r = count; t = Math.Tau * i / count; }
            targets[i] = layout == "gaussian" ? (random.Gaussian(), random.Gaussian()) : (r * Math.Cos(t), r * Math.Sin(t));
            centerX += targets[i].X;
            centerY += targets[i].Y;
        }
        centerX /= count;
        centerY /= count;
        var meanSquare = 0d;
        var area = 0d;
        var order = new int[count];
        for (var i = 0; i < count; i++)
        {
            targets[i] = (targets[i].X - centerX, targets[i].Y - centerY);
            meanSquare += targets[i].X * targets[i].X + targets[i].Y * targets[i].Y;
            area += Math.Pow(systems[i].Radius + SystemGap / 2, 2);
            order[i] = i;
        }
        meanSquare /= count;
        var scale = meanSquare > 0 ? Math.Sqrt(area / meanSquare) : 1;
        for (var i = 0; i < count; i++) targets[i] = (targets[i].X * scale, targets[i].Y * scale);
        Array.Sort(order, (a, b) =>
        {
            var comparison = Length(targets[a].X, targets[a].Y).CompareTo(Length(targets[b].X, targets[b].Y));
            return comparison == 0 ? a.CompareTo(b) : comparison;
        });
        var placed = new List<SystemData>();
        foreach (var index in order)
        {
            var system = systems[index];
            var target = targets[index];
            if (placed.Count == 0) { system.X = target.X; system.Y = target.Y; placed.Add(system); continue; }
            var candidates = new List<(double X, double Y, int Order)>();
            foreach (var other in placed)
            {
                var separation = system.Radius + other.Radius + SystemGap;
                AddTangent(target.X - other.X, target.Y - other.Y);
                AddTangent(-other.X, -other.Y);
                void AddTangent(double dx, double dy)
                {
                    var length = Length(dx, dy);
                    if (length == 0) { dx = 1; dy = 0; length = 1; }
                    candidates.Add((other.X + dx * separation / length, other.Y + dy * separation / length, candidates.Count));
                }
            }
            for (var a = 0; a < placed.Count; a++)
            {
                var first = placed[a];
                var firstRadius = system.Radius + first.Radius + SystemGap;
                for (var b = 0; b < a; b++)
                {
                    var second = placed[b];
                    var secondRadius = system.Radius + second.Radius + SystemGap;
                    var dx = second.X - first.X;
                    var dy = second.Y - first.Y;
                    var distance = Length(dx, dy);
                    if (distance > firstRadius + secondRadius || distance < Math.Abs(firstRadius - secondRadius)) continue;
                    var along = (firstRadius * firstRadius - secondRadius * secondRadius + distance * distance) / (2 * distance);
                    var height = Math.Sqrt(Math.Max(0, firstRadius * firstRadius - along * along));
                    var baseX = first.X + along * dx / distance;
                    var baseY = first.Y + along * dy / distance;
                    var offsetX = -dy * height / distance;
                    var offsetY = dx * height / distance;
                    candidates.Add((baseX + offsetX, baseY + offsetY, candidates.Count));
                    candidates.Add((baseX - offsetX, baseY - offsetY, candidates.Count));
                }
            }
            var rightmost = placed[0];
            foreach (var other in placed) if (other.X + other.Radius > rightmost.X + rightmost.Radius) rightmost = other;
            candidates.Add((rightmost.X + rightmost.Radius + system.Radius + SystemGap, rightmost.Y, candidates.Count));
            candidates.Sort((a, b) =>
            {
                var comparison = (Math.Pow(a.X - target.X, 2) + Math.Pow(a.Y - target.Y, 2)).CompareTo(Math.Pow(b.X - target.X, 2) + Math.Pow(b.Y - target.Y, 2));
                return comparison == 0 ? a.Order.CompareTo(b.Order) : comparison;
            });
            foreach (var candidate in candidates)
            {
                var fits = true;
                foreach (var other in placed)
                    if (Length(candidate.X - other.X, candidate.Y - other.Y) < system.Radius + other.Radius + SystemGap - 1e-7) { fits = false; break; }
                if (!fits) continue;
                system.X = candidate.X;
                system.Y = candidate.Y;
                placed.Add(system);
                break;
            }
            if (placed.Count == 0 || placed[^1] != system) throw new InvalidOperationException("Unable to place solar system.");
        }
    }

    private static double Length(double x, double y) => Math.Sqrt(x * x + y * y);

    private sealed class Body
    {
        public int Parent, System, Celestial, SurfaceSeed, Frame;
        public UniverseBodyRole Role;
        public double X, Y, Radius;
    }

    private sealed class SystemData
    {
        public int Id, Sun;
        public double X, Y, Radius;
    }
}
