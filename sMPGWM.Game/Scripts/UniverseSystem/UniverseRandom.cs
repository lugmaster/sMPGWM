using System;
using System.Buffers.Binary;

namespace sMPGWM.Scripts.UniverseSystem;

// MT19937 integer seeding and draws match the authoring generator's Python Random.
internal sealed class UniverseRandom
{
    private readonly uint[] _state = new uint[624];
    private int _index = 624;
    private double? _gaussian;

    public UniverseRandom(string seed)
    {
        var bytes = Convert.FromHexString(seed);
        var words = new uint[bytes.Length / 4];
        for (var w = 0; w < words.Length; w++) words[w] = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(bytes.Length - (w + 1) * 4, 4));
        var length = words.Length;
        while (length > 1 && words[length - 1] == 0) length--;
        unchecked
        {
            _state[0] = 19650218;
            for (var n = 1; n < 624; n++) _state[n] = 1812433253U * (_state[n - 1] ^ (_state[n - 1] >> 30)) + (uint)n;
            var i = 1;
            var j = 0;
            for (var k = Math.Max(624, length); k > 0; k--)
            {
                _state[i] = (_state[i] ^ ((_state[i - 1] ^ (_state[i - 1] >> 30)) * 1664525U)) + words[j] + (uint)j;
                i++; j++;
                if (i >= 624) { _state[0] = _state[623]; i = 1; }
                if (j >= length) j = 0;
            }
            for (var k = 623; k > 0; k--)
            {
                _state[i] = (_state[i] ^ ((_state[i - 1] ^ (_state[i - 1] >> 30)) * 1566083941U)) - (uint)i;
                i++;
                if (i >= 624) { _state[0] = _state[623]; i = 1; }
            }
            _state[0] = 0x80000000U;
        }
    }

    private uint NextUInt()
    {
        if (_index >= 624)
        {
            for (var k = 0; k < 624; k++)
            {
                var y = (_state[k] & 0x80000000U) | (_state[(k + 1) % 624] & 0x7fffffffU);
                _state[k] = _state[(k + 397) % 624] ^ (y >> 1) ^ ((y & 1) == 0 ? 0U : 0x9908b0dfU);
            }
            _index = 0;
        }
        var value = _state[_index++];
        value ^= value >> 11;
        value ^= (value << 7) & 0x9d2c5680U;
        value ^= (value << 15) & 0xefc60000U;
        return value ^ (value >> 18);
    }

    public double NextDouble() => ((NextUInt() >> 5) * 67108864d + (NextUInt() >> 6)) / 9007199254740992d;

    public int Next(int exclusiveMaximum)
    {
        if (exclusiveMaximum <= 0) throw new ArgumentOutOfRangeException(nameof(exclusiveMaximum));
        var bits = 0;
        for (var n = exclusiveMaximum; n != 0; n >>= 1) bits++;
        uint value;
        do { value = NextUInt() >> (32 - bits); } while (value >= exclusiveMaximum);
        return (int)value;
    }

    public int Range(int[] range) => range[0] + Next(range[1] - range[0] + 1);

    public double Gaussian()
    {
        if (_gaussian.HasValue)
        {
            var result = _gaussian.Value;
            _gaussian = null;
            return result;
        }
        var angle = NextDouble() * Math.Tau;
        var radius = Math.Sqrt(-2 * Math.Log(1 - NextDouble()));
        _gaussian = Math.Sin(angle) * radius;
        return Math.Cos(angle) * radius;
    }
}
