namespace sMPGWM.Scripts.NetworkSystem;

internal readonly record struct CraftingCommand(string Epoch, int Ship, long Generation, long Token,
    long Request, CraftingAction Action, long Station, int Recipe, long SourceItem, int Quantity,
    long AccountRevision, long InventoryRevision, long CraftingRevision, int DestinationSlot, bool CraftSubcomponents);
