namespace sMPGWM.Scripts.NetworkSystem;

internal readonly record struct TradeCommand(string Epoch, int Ship, long Generation, long Token, long Request,
    bool Purchase, long Station, int Definition, long Quantity, long AccountRevision, long InventoryRevision, long TraderRevision);
