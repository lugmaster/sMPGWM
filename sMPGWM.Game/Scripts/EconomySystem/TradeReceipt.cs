namespace sMPGWM.Scripts.EconomySystem;

public sealed record TradeReceipt(long AccountId, long StationId, int DefinitionIndex, long Quantity,
    bool Purchase, long Total, long AccountBalance, long AccountRevision, long TraderBalance,
    long TraderAccountRevision, long Stock, long TraderRevision, long InventoryRevision);
