using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Godot;
namespace sMPGWM.Scripts.AsteroidSystem;
public sealed class WarpedAsteroidFieldPlacement : IAsteroidFieldPlacement
{
    public async Task<Vector2[]> PlaceAsync(AsteroidPlannedInstance[] instances, float radius, ulong seed,
        AsteroidGenerationDefinition settings, Func<Task> yieldToFrame, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var result = new Vector2[instances.Length];
        var random = new AsteroidRandom(seed);
        var slice = Stopwatch.StartNew();
        for (var slot = 0; slot < instances.Length; slot++)
        {
            var layer = slot % settings.Layers;
            var rotation = layer * settings.LayerRotation;
            var cosine = Math.Cos(rotation);
            var sine = Math.Sin(rotation);
            var accepted = false;
            for (var candidate = 0; candidate < settings.CandidatesPerInstance; candidate++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (slice.Elapsed.TotalMilliseconds >= 4) { await yieldToFrame(); cancellation.ThrowIfCancellationRequested(); slice.Restart(); }
                var r = Math.Sqrt(random.Unit());
                var angle = random.Unit() * Math.Tau;
                var x = r * Math.Cos(angle);
                var y = r * Math.Sin(angle);
                var dxMask = (x - layer * settings.LayerShift) * cosine + y * sine;
                var dyMask = -(x - layer * settings.LayerShift) * sine + y * cosine;
                if (random.Unit() > Density(dxMask, dyMask, seed, settings)) continue;
                result[slot] = new Vector2((float)(x * radius), (float)(y * radius));
                accepted = true;
                break;
            }
            if (!accepted)
                throw new InvalidOperationException($"Asteroid density sampling failed: seed={seed}, slot={slot}, count={instances.Length}, radius={radius}, candidates={settings.CandidatesPerInstance}.");
        }
        return result;
    }

    private static double Density(double x, double y, ulong seed, AsteroidGenerationDefinition settings)
    {
        var qx = x + settings.WarpAmplitude * Noise(x * settings.WarpFrequency, y * settings.WarpFrequency, seed);
        var qy = y + settings.WarpAmplitude * Noise(x * settings.WarpFrequency, y * settings.WarpFrequency, seed ^ 0x9E3779B97F4A7C15UL);
        var radius = Math.Sqrt(qx * qx + qy * qy);
        var core = Math.Clamp(1 - radius / settings.CoreRadius, 0, 1);
        var angle = Math.Atan2(qy, qx) - radius * settings.ArmWinding;
        var armDistance = Math.Abs(Math.Sin(angle * settings.ArmCount / 2));
        var arms = Math.Clamp(1 - armDistance / settings.ArmWidth, 0, 1);
        var envelope = Math.Clamp(1 - radius * radius, 0, 1);
        var total = 0d;
        var weight = 1d;
        var sum = 0d;
        var frequency = settings.NoiseFrequency;
        for (var octave = 0; octave < settings.NoiseOctaves; octave++)
        {
            total += Noise(qx * frequency, qy * frequency, seed + (ulong)octave) * weight;
            sum += weight; weight *= 0.5; frequency *= 2;
        }
        var noise = total / sum;
        var value = settings.Ridged ? 1 - Math.Abs(noise) : (noise + 1) / 2;
        var mask = Math.Max(core, Math.Max(arms * envelope, envelope * settings.OuterDensity));
        return Math.Pow(Math.Clamp(mask * (settings.NoiseFloor + value * (1 - settings.NoiseFloor)), 0, 1), settings.PowerExponent);
    }

    private static double Noise(double x, double y, ulong seed)
    {
        var ix = (long)Math.Floor(x); var iy = (long)Math.Floor(y);
        var tx = x - ix; var ty = y - iy;
        tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty);
        double Sample(long px, long py) => (AsteroidSeed.Derive(seed, px, py, 41) >> 11) * (2.0 / 9007199254740992.0) - 1;
        var a = Sample(ix, iy); var b = Sample(ix + 1, iy);
        var c = Sample(ix, iy + 1); var d = Sample(ix + 1, iy + 1);
        return (a + (b - a) * tx) * (1 - ty) + (c + (d - c) * tx) * ty;
    }
}
