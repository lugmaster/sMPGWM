using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

internal sealed record TradingCarryState(int Definition, int Quantity, bool Purchase, long AccountId,
    long AccountRevision, long InventoryRevision, long TraderRevision, long Token, long ControlGeneration,
    ItemEntityId SourceItem, int SourceSlot);
