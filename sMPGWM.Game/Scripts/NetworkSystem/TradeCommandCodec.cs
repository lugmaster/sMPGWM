using Godot;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class TradeCommandCodec
{
    internal const int Epoch = 0, Ship = 1, Generation = 2, Token = 3, Request = 4, Purchase = 5,
        Station = 6, Definition = 7, Quantity = 8, AccountRevision = 9, InventoryRevision = 10, TraderRevision = 11, Count = 12;
    internal static Array Encode(TradeCommand command) => new() { command.Epoch, command.Ship, command.Generation,
        command.Token, command.Request, command.Purchase, command.Station, command.Definition, command.Quantity,
        command.AccountRevision, command.InventoryRevision, command.TraderRevision };
    internal static bool TryDecode(Array row, out TradeCommand command)
    {
        command = default;
        if (row.Count != Count || row[Epoch].VariantType != Variant.Type.String || row[Purchase].VariantType != Variant.Type.Bool) return false;
        for (var i = 1; i < Count; i++)
            if (i != Purchase && (row[i].VariantType != Variant.Type.Int || row[i].AsInt64() < 0 || row[i].AsInt64() == long.MaxValue)) return false;
        if (row[Epoch].AsString().Length is < 1 or > 128 || row[Ship].AsInt64() is <= 0 or > int.MaxValue ||
            row[Definition].AsInt64() > int.MaxValue || row[Generation].AsInt64() == 0 || row[Token].AsInt64() == 0 ||
            row[Request].AsInt64() == 0 || row[Station].AsInt64() == 0 || row[Quantity].AsInt64() == 0) return false;
        command = new(row[Epoch].AsString(), row[Ship].AsInt32(), row[Generation].AsInt64(), row[Token].AsInt64(),
            row[Request].AsInt64(), row[Purchase].AsBool(), row[Station].AsInt64(), row[Definition].AsInt32(),
            row[Quantity].AsInt64(), row[AccountRevision].AsInt64(), row[InventoryRevision].AsInt64(), row[TraderRevision].AsInt64());
        return true;
    }
}
