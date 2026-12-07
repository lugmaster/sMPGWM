using Godot;
using sMPGWM.Scripts.ItemSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class CraftingCommandCodec
{
    internal const int Epoch = 0, Ship = 1, Generation = 2, Token = 3, Request = 4, Action = 5,
        Station = 6, Recipe = 7, SourceItem = 8, Quantity = 9, AccountRevision = 10,
        InventoryRevision = 11, CraftingRevision = 12, DestinationSlot = 13, CraftSubcomponents = 14, Count = 15;

    internal static Array Encode(CraftingCommand command) => new() { command.Epoch, command.Ship,
        command.Generation, command.Token, command.Request, (int)command.Action, command.Station,
        command.Recipe, command.SourceItem, command.Quantity, command.AccountRevision,
        command.InventoryRevision, command.CraftingRevision, command.DestinationSlot, command.CraftSubcomponents };

    internal static bool TryDecode(Array row, out CraftingCommand command)
    {
        command = default;
        if (row.Count != Count || row[Epoch].VariantType != Variant.Type.String ||
            row[Epoch].AsString().Length is < 1 or > 128 || row[CraftSubcomponents].VariantType != Variant.Type.Bool) return false;
        for (var index = 1; index < CraftSubcomponents; index++)
            if (row[index].VariantType != Variant.Type.Int || row[index].AsInt64() == long.MaxValue ||
                row[index].AsInt64() < (index is Recipe or DestinationSlot ? -1 : 0)) return false;
        if (row[Ship].AsInt64() is <= 0 or > int.MaxValue || row[Generation].AsInt64() == 0 ||
            row[Token].AsInt64() == 0 || row[Request].AsInt64() == 0 || row[Station].AsInt64() == 0 ||
            row[Action].AsInt64() > (int)CraftingAction.PickupAll || row[Recipe].AsInt64() > int.MaxValue ||
            row[Quantity].AsInt64() > int.MaxValue || row[DestinationSlot].AsInt64() >= ItemContainer.MaxCapacity) return false;
        var action = (CraftingAction)row[Action].AsInt32();
        var recipe = row[Recipe].AsInt32();
        var source = row[SourceItem].AsInt64();
        var quantity = row[Quantity].AsInt32();
        var destination = row[DestinationSlot].AsInt32();
        var craftSubcomponents = row[CraftSubcomponents].AsBool();
        if (action != CraftingAction.Enqueue && craftSubcomponents) return false;
        if (action == CraftingAction.Enqueue && (recipe < 0 || source != 0 || quantity <= 0 || destination != -1) ||
            action == CraftingAction.CancelRecipe && (recipe < 0 || source != 0 || quantity != 0 || destination != -1) ||
            action is CraftingAction.CancelAll or CraftingAction.PickupAll && (recipe != -1 || source != 0 || quantity != 0 || destination != -1) ||
            action == CraftingAction.Pickup && (recipe != -1 || source <= 0 || quantity <= 0)) return false;
        command = new(row[Epoch].AsString(), row[Ship].AsInt32(), row[Generation].AsInt64(), row[Token].AsInt64(),
            row[Request].AsInt64(), action, row[Station].AsInt64(), recipe, source, quantity,
            row[AccountRevision].AsInt64(), row[InventoryRevision].AsInt64(), row[CraftingRevision].AsInt64(), destination, craftSubcomponents);
        return true;
    }
}
