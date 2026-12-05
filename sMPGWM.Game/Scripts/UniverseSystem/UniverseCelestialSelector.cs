using System;
using System.Collections.Generic;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;

namespace sMPGWM.Scripts.UniverseSystem;

internal sealed class UniverseCelestialSelector
{
    private readonly UniversePreset _preset;
    private readonly int[][] _frameUsage;

    public UniverseCelestialSelector(UniversePreset preset)
    {
        _preset = preset;
        _frameUsage = new int[preset.Celestials.Length][];
        for (var i = 0; i < _frameUsage.Length; i++) _frameUsage[i] = new int[UniverseGenerator.VariantCount];
    }

    public int Select(UniverseBodyRole role, int size, int body, int[] usage, int avoid, string requiredGameType)
    {
        var eligible = new List<int>();
        for (var i = 0; i < _preset.Celestials.Length; i++)
        {
            var definition = _preset.Celestials[i];
            if ((requiredGameType.Length == 0 || definition.GameType == requiredGameType) &&
                Array.IndexOf(definition.Roles, role) >= 0 && Array.IndexOf(definition.Sizes, size) >= 0)
                eligible.Add(i);
        }
        if (eligible.Count == 0) throw new ArgumentException($"No eligible celestial for {role}, size {size}.");
        if (eligible.Count > 1 && avoid >= 0) eligible.Remove(avoid);
        var equalWeights = true;
        var firstWeight = _preset.Celestials[eligible[0]].Weight;
        var total = 0d;
        foreach (var index in eligible)
        {
            var weight = _preset.Celestials[index].Weight;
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
            selected = pool[(int)Choice(pool.Count, "scoped-exhaustion-sha256-v1", "preset", _preset.Seed, 0, body)];
        }
        else
        {
            var remaining = (double)Choice(9007199254740992L, "weighted-preset-sha256-v1", _preset.Seed, body) / 9007199254740992d * total;
            selected = eligible[^1];
            foreach (var index in eligible)
            {
                if (remaining < _preset.Celestials[index].Weight) { selected = index; break; }
                remaining -= _preset.Celestials[index].Weight;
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

    public int SelectFrame(int celestial, int id)
    {
        var counts = _frameUsage[celestial];
        var least = int.MaxValue;
        foreach (var count in counts) least = Math.Min(least, count);
        var frames = new List<int>(UniverseGenerator.VariantCount);
        for (var f = 0; f < counts.Length; f++) if (counts[f] == least) frames.Add(f);
        var frame = frames[(int)Choice(frames.Count, "static-variant-v1", _preset.Seed, _preset.Celestials[celestial].Id, id)];
        counts[frame]++;
        return frame;
    }

    public int SurfaceSeed(int celestial) =>
        (int)(Digest(new object[] { "world-preset-sha256-v3", _preset.Seed, _preset.Celestials[celestial].Id }) % int.MaxValue) + 1;
}
