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
    TraderCapacityReached,
    CargoFull,
    StaleState,
    AccessLost,
    Overflow,
    Busy,
    InstallationFailed
}
