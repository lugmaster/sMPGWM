using System;
using System.Globalization;
using Godot;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.AsteroidSystem;

internal static class AsteroidMiningCodec
{
    internal static Array Encode(AsteroidMiningSnapshot state) => new()
    {
        state.Id, state.InitialHardness, state.CurrentHardness, state.InitialResourceAmount,
        state.ProcessedThreshold, state.YieldRemainder.ToString(CultureInfo.InvariantCulture),
        state.Active, state.Generation, state.Revision, state.DepletionTick
    };

    internal static bool TryDecode(Array row, out AsteroidMiningSnapshot state)
    {
        state = default;
        if (row.Count != 10 || !Integer(row[0], 1, long.MaxValue - 1, out var id) ||
            !Number(row[1], out var initial) || !Number(row[2], out var current) ||
            !Integer(row[3], 0, int.MaxValue, out var amount) || !Integer(row[4], 0, 10, out var threshold) ||
            row[5].VariantType != Variant.Type.String || row[5].AsString().Length > 64 ||
            !decimal.TryParse(row[5].AsString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var remainder) ||
            row[6].VariantType != Variant.Type.Bool || !Integer(row[7], 1, long.MaxValue - 1, out var generation) ||
            !Integer(row[8], 1, long.MaxValue - 1, out var revision) || !Integer(row[9], -1, long.MaxValue - 1, out var deadline)) return false;
        state = new(id, initial, current, (int)amount, (int)threshold, remainder, row[6].AsBool(), generation, revision, deadline);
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
