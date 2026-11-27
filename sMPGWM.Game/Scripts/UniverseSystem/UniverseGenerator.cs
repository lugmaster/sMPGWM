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
    private static readonly int[] Radii = { 8, 14, 22, 32 };
    private static readonly int[] SunRadii = { 36, 52, 72, 96 };
    private const double MoonToPlanetRadiusRatio = 0.27;
    private const double SystemGap = 16;

    public static UniverseManifest GenerateDefault() => Generate(UniversePreset.LoadDefault());

    public static UniverseManifest Generate(UniversePreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        var random = new UniverseRandom(preset.LayoutSeed);
        var bodies = new List<Body>();
        var systems = new List<SystemData>();
        var frameUsage = new int[preset.Orbs.Length][];
        for (var i = 0; i < frameUsage.Length; i++) frameUsage[i] = new int[VariantCount];
        var sizes = new List<int>();
        for (var size = 3; size >= 0; size--)
        {
            var count = random.Range(preset.Systems[size]);
            for (var i = 0; i < count; i++) sizes.Add(size);
        }
        var largestCore = 0d;
        for (var i = 0; i < sizes.Count; i++)
        {
            var usage = new int[preset.Orbs.Length];
            var sun = AddBody(UniverseBodyRole.Sun, sizes[i], 0, 0, -1, i, usage);
            largestCore = Math.Max(largestCore, bodies[sun].CoreRadius);
            var radius = bodies[sun].Radius;
            var orbit = radius + 24;
            var count = random.Range(preset.Planets);
            for (var n = 0; n < count; n++)
            {
                var size = preset.Sizes[random.Next(preset.Sizes.Length)];
                var moonCount = random.Range(preset.Moons[size]);
                var extent = Radii[size] + (moonCount > 0 ? 36 + 22 * moonCount : 0);
                orbit += extent + 30;
                var angle = random.NextDouble() * Math.Tau;
                var x = orbit * Math.Cos(angle);
                var y = orbit * Math.Sin(angle);
                var planet = AddBody(UniverseBodyRole.Planet, size, x, y, sun, i, usage);
                radius = Math.Max(radius, orbit + bodies[planet].Radius);
                var moonUsage = new int[preset.Orbs.Length];
                for (var m = 0; m < moonCount; m++)
                {
                    var a = random.NextDouble() * Math.Tau;
                    var r = Radii[size] + 28 + 22 * m;
                    var moon = AddBody(UniverseBodyRole.Moon, size, x + r * Math.Cos(a), y + r * Math.Sin(a), planet, i, moonUsage);
                    radius = Math.Max(radius, orbit + r + bodies[moon].Radius);
                }
                orbit += extent;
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
        var scale = preset.LargestSunDiameter / (largestCore * 2);
        var bounds = new Vector2((float)((right - left) * scale), (float)((bottom - top) * scale));
        var result = new UniverseBody[bodies.Count];
        var spawnBody = -1;
        var spawnDistance = double.PositiveInfinity;
        for (var i = 0; i < bodies.Count; i++)
        {
            var body = bodies[i];
            var system = systems[body.System];
            var x = (body.X + system.X - left) * scale;
            var y = (body.Y + system.Y - top) * scale;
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
                (float)(body.Radius * scale), (float)(body.CoreRadius * scale), body.Orb, body.SurfaceSeed, body.Frame,
                (float)rotation, light, body.Role == UniverseBodyRole.Sun);
            var distance = x * x + (bounds.Y - y) * (bounds.Y - y);
            if (body.Role == UniverseBodyRole.Planet && distance < spawnDistance) { spawnDistance = distance; spawnBody = i; }
        }
        if (spawnBody < 0) throw new InvalidOperationException("Generated universe has no spawn planet.");
        var systemResult = new UniverseSystemDefinition[systems.Count];
        for (var i = 0; i < systemResult.Length; i++)
        {
            var s = systems[i];
            systemResult[i] = new UniverseSystemDefinition(i, s.Sun, new Vector2((float)((s.X - left) * scale), (float)((s.Y - top) * scale)), (float)(s.Radius * scale));
        }
        return new UniverseManifest(preset.Seed, preset.Identity, bounds, result[spawnBody].Position, spawnBody, result, systemResult, preset.Orbs);

        int AddBody(UniverseBodyRole role, int size, double x, double y, int parent, int system, int[] usage)
        {
            var id = bodies.Count;
            var avoid = role == UniverseBodyRole.Moon ? bodies[parent].Orb : -1;
            var orb = SelectOrb(preset, role, size, id, usage, avoid);
            var definition = preset.Orbs[orb];
            var coreRadius = role switch
            {
                UniverseBodyRole.Sun => SunRadii[size],
                UniverseBodyRole.Moon => bodies[parent].CoreRadius * MoonToPlanetRadiusRatio,
                _ => Radii[size]
            };
            var multiplier = role != UniverseBodyRole.Sun ? 1 : definition.SceneType switch { "star" => 2, "gas_giant_2" => 3, _ => 1 };
            var counts = frameUsage[orb];
            var least = int.MaxValue;
            foreach (var count in counts) least = Math.Min(least, count);
            var frames = new List<int>(VariantCount);
            for (var f = 0; f < counts.Length; f++) if (counts[f] == least) frames.Add(f);
            var frame = frames[(int)Choice(frames.Count, "static-variant-v1", preset.Seed, definition.Id, id)];
            counts[frame]++;
            var surfaceSeed = (int)(Digest(new object[] { "world-preset-sha256-v3", preset.Seed, definition.Id }) % int.MaxValue) + 1;
            bodies.Add(new Body { Parent = parent, System = system, Role = role, X = x, Y = y, Radius = coreRadius * multiplier,
                CoreRadius = coreRadius, Orb = orb, SurfaceSeed = surfaceSeed, Frame = frame });
            return id;
        }
    }

    private static int SelectOrb(UniversePreset preset, UniverseBodyRole role, int size, int body, int[] usage, int avoid)
    {
        var eligible = new List<int>();
        for (var i = 0; i < preset.Orbs.Length; i++)
            if (Array.IndexOf(preset.Orbs[i].Roles, role) >= 0 && Array.IndexOf(preset.Orbs[i].Sizes, size) >= 0) eligible.Add(i);
        if (eligible.Count == 0) throw new ArgumentException($"No eligible orb for {role}, size {size}.");
        if (eligible.Count > 1 && avoid >= 0) eligible.Remove(avoid);
        var equalWeights = true;
        var firstWeight = preset.Orbs[eligible[0]].Weight;
        var total = 0d;
        foreach (var index in eligible)
        {
            var weight = preset.Orbs[index].Weight;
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
                if (remaining < preset.Orbs[index].Weight) { selected = index; break; }
                remaining -= preset.Orbs[index].Weight;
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
        public int Parent, System, Orb, SurfaceSeed, Frame;
        public UniverseBodyRole Role;
        public double X, Y, Radius, CoreRadius;
    }

    private sealed class SystemData
    {
        public int Id, Sun;
        public double X, Y, Radius;
    }
}
