using System;
using Godot;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.AsteroidSystem;

internal static class AsteroidMiningCodec
{
    internal const int Stride = 13;
    internal const int Id = 0, InitialHardness = 1, CurrentHardness = 2, ResourceAmount = 3,
        Threshold = 4, RemainderLow = 5, RemainderMid = 6, RemainderHigh = 7, RemainderFlags = 8,
        Active = 9, Generation = 10, Revision = 11, DepletionTick = 12;

    internal static void Write(Array rows, int offset, AsteroidMiningSnapshot state)
    {
        Span<int> remainder = stackalloc int[4];
        decimal.GetBits(state.YieldRemainder, remainder);
        rows[offset + Id] = state.Id;
        rows[offset + InitialHardness] = state.InitialHardness;
        rows[offset + CurrentHardness] = state.CurrentHardness;
        rows[offset + ResourceAmount] = state.InitialResourceAmount;
        rows[offset + Threshold] = state.ProcessedThreshold;
        rows[offset + RemainderLow] = remainder[0];
        rows[offset + RemainderMid] = remainder[1];
        rows[offset + RemainderHigh] = remainder[2];
        rows[offset + RemainderFlags] = remainder[3];
        rows[offset + Active] = state.Active;
        rows[offset + Generation] = state.Generation;
        rows[offset + Revision] = state.Revision;
        rows[offset + DepletionTick] = state.DepletionTick;
    }

    internal static bool TryDecode(Array rows, int offset, out AsteroidMiningSnapshot state)
    {
        state = default;
        if (offset < 0 || offset > rows.Count - Stride || !Integer(rows[offset + Id], 1, long.MaxValue - 1, out var id) ||
            !Number(rows[offset + InitialHardness], out var initial) || !Number(rows[offset + CurrentHardness], out var current) ||
            !Integer(rows[offset + ResourceAmount], 0, int.MaxValue, out var amount) ||
            !Integer(rows[offset + Threshold], 0, 10, out var threshold) ||
            !Integer(rows[offset + RemainderLow], int.MinValue, int.MaxValue, out var low) ||
            !Integer(rows[offset + RemainderMid], int.MinValue, int.MaxValue, out var mid) ||
            !Integer(rows[offset + RemainderHigh], int.MinValue, int.MaxValue, out var high) ||
            !Integer(rows[offset + RemainderFlags], int.MinValue, int.MaxValue, out var flags) ||
            ((uint)flags & 0x7F00FFFFu) != 0 || ((uint)flags >> 16 & 0xFF) > 28 ||
            rows[offset + Active].VariantType != Variant.Type.Bool ||
            !Integer(rows[offset + Generation], 1, long.MaxValue - 1, out var generation) ||
            !Integer(rows[offset + Revision], 1, long.MaxValue - 1, out var revision) ||
            !Integer(rows[offset + DepletionTick], -1, long.MaxValue - 1, out var deadline)) return false;
        var remainder = new decimal((int)low, (int)mid, (int)high, flags < 0, (byte)((uint)flags >> 16));
        state = new(id, initial, current, (int)amount, (int)threshold, remainder, rows[offset + Active].AsBool(), generation, revision, deadline);
        return AsteroidMiningState.IsValid(state);
    }

    internal static bool Integer(Variant value, long min, long max, out long result)
    {
        result = 0;
        if (value.VariantType != Variant.Type.Int) return false;
        result = value.AsInt64();
        return result >= min && result <= max;
    }

    private static bool Number(Variant value, out double result)
    {
        result = 0;
        if (value.VariantType is not (Variant.Type.Float or Variant.Type.Int)) return false;
        result = value.AsDouble();
        return double.IsFinite(result);
    }
}
