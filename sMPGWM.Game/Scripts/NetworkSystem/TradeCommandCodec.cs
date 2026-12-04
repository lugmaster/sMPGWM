using Godot;
using sMPGWM.Scripts.ItemSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class TradeCommandCodec
{
    internal const int Epoch = 0, Ship = 1, Generation = 2, Token = 3, Request = 4, Action = 5,
        Station = 6, Definition = 7, SourceItem = 8, Quantity = 9, AccountRevision = 10,
        InventoryRevision = 11, TraderRevision = 12, DestinationSlot = 13, TargetItem = 14, Count = 15;

    internal static Array Encode(TradeCommand command) => new() { command.Epoch, command.Ship, command.Generation,
        command.Token, command.Request, (int)command.Action, command.Station, command.Definition, command.SourceItem,
        command.Quantity, command.AccountRevision, command.InventoryRevision, command.TraderRevision,
        command.DestinationSlot, command.TargetItem };

    internal static bool TryDecode(Array row, out TradeCommand command)
    {
        command = default;
        if (row.Count != Count || row[Epoch].VariantType != Variant.Type.String) return false;
        for (var index = 1; index < Count; index++)
            if (row[index].VariantType != Variant.Type.Int || row[index].AsInt64() == long.MaxValue ||
                row[index].AsInt64() < (index == DestinationSlot ? -1 : 0)) return false;
        if (row[Epoch].AsString().Length is < 1 or > 128 || row[Ship].AsInt64() is <= 0 or > int.MaxValue ||
            row[Definition].AsInt64() > int.MaxValue || row[Generation].AsInt64() == 0 || row[Token].AsInt64() == 0 ||
            row[Request].AsInt64() == 0 || row[Station].AsInt64() == 0 || row[SourceItem].AsInt64() == 0 ||
            row[Quantity].AsInt64() is <= 0 or > int.MaxValue || row[Action].AsInt64() > (int)TradeAction.RearrangeTrader ||
            row[DestinationSlot].AsInt64() >= ItemContainer.MaxCapacity ||
            row[Action].AsInt64() == (int)TradeAction.RearrangeTrader && row[DestinationSlot].AsInt64() < 0 ||
            row[Action].AsInt64() != (int)TradeAction.RearrangeTrader && row[TargetItem].AsInt64() != 0) return false;
        command = new(row[Epoch].AsString(), row[Ship].AsInt32(), row[Generation].AsInt64(), row[Token].AsInt64(),
            row[Request].AsInt64(), (TradeAction)row[Action].AsInt32(), row[Station].AsInt64(), row[Definition].AsInt32(),
            row[SourceItem].AsInt64(), row[Quantity].AsInt64(), row[AccountRevision].AsInt64(),
            row[InventoryRevision].AsInt64(), row[TraderRevision].AsInt64(), row[DestinationSlot].AsInt32(), row[TargetItem].AsInt64());
        return true;
    }
}
