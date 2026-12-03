using System;
using Godot;
using sMPGWM.Scripts.SpaceStationSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

public static class StationDockingCodec
{
    public const int FieldCount = 11;

    public static Array Encode(int entity, StationDockingState state) =>
        [entity, state.Revision, state.ReservationId, state.StationId, state.HubIndex, (int)state.Phase,
            state.PermissionExpiresTick, state.LandingStartTick, state.LandingStartPosition.X,
            state.LandingStartPosition.Y, state.ControlGeneration];

    public static bool TryDecode(Array row, out int entity, out StationDockingState state)
    {
        entity = 0;
        state = StationDockingState.Empty;
        if (row.Count != FieldCount) return false;
        for (var index = 0; index < FieldCount; index++)
        {
            if (index is 8 or 9)
            {
                if (row[index].VariantType is not (Variant.Type.Float or Variant.Type.Int) ||
                    !double.IsFinite(row[index].AsDouble()) || Math.Abs(row[index].AsDouble()) > float.MaxValue) return false;
            }
            else if (row[index].VariantType != Variant.Type.Int) return false;
        }
        if (row[0].AsInt64() is <= 0 or > int.MaxValue || row[1].AsInt64() < 0 ||
            row[2].AsInt64() < 0 || row[3].AsInt64() < 0 || row[4].AsInt64() is < -1 or > int.MaxValue ||
            row[5].AsInt64() is < 0 or > 2 || row[6].AsInt64() < 0 || row[7].AsInt64() < 0 ||
            row[10].AsInt64() < 0) return false;
        entity = row[0].AsInt32();
        state = new(row[1].AsInt64(), row[2].AsInt64(), row[3].AsInt64(), row[4].AsInt32(),
            (StationDockingPhase)row[5].AsInt32(), row[6].AsInt64(), row[7].AsInt64(),
            new Vector2(row[8].AsSingle(), row[9].AsSingle()), row[10].AsInt64());
        return state.IsValid;
    }
}
