namespace sMPGWM.Scripts.EconomySystem;

public enum TradeResult
{
    Success,
    InvalidQuantity,
    UnknownResource,
    InsufficientPlayerFunds,
    InsufficientTraderFunds,
    InsufficientStock,
    InsufficientCargo,
    CargoFull,
    TraderInventoryFull,
    StaleState,
    AccessLost,
    Overflow,
    Busy,
    InstallationFailed
}
