using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.UniverseSystem;

internal static class UniverseSystemPacker
{
    private const double SystemGap = 16;

    public static (double X, double Y)[] Pack(ReadOnlySpan<double> radii, string layout, UniverseRandom random)
    {
        var count = radii.Length;
        var systems = new Circle[count];
        for (var i = 0; i < count; i++) systems[i] = new Circle { Radius = radii[i] };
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
        var placed = new List<Circle>();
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
        var positions = new (double X, double Y)[count];
        for (var i = 0; i < count; i++) positions[i] = (systems[i].X, systems[i].Y);
        return positions;
    }

    private static double Length(double x, double y) => Math.Sqrt(x * x + y * y);

    private sealed class Circle
    {
        public double X, Y, Radius;
    }
}
