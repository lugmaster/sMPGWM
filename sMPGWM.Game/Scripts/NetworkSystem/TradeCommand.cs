namespace sMPGWM.Scripts.NetworkSystem;

internal readonly record struct TradeCommand(string Epoch, int Ship, long Generation, long Token, long Request,
    TradeAction Action, long Station, int Definition, long SourceItem, long Quantity, long AccountRevision,
    long InventoryRevision, long TraderRevision, int DestinationSlot, long TargetItem);
