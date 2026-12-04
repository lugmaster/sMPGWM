using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

internal sealed record TradingCarryState(int Definition, long Quantity, bool Purchase, long AccountId,
    long AccountRevision, long InventoryRevision, long TraderRevision, long Token, long ControlGeneration,
    ItemEntityId? CargoEntity);
