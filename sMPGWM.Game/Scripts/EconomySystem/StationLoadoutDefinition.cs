using System;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.EconomySystem;

public sealed record StationLoadoutDefinition : GameplayDefinition
{
    public long StockCapacityPerItem { get; }
    public long ReplenishmentIntervalSeconds { get; }
    public long ReplenishmentIntervalTicks { get; }
    public long StartingCurrency { get; }

    public StationLoadoutDefinition(string id, long stockCapacityPerItem, long replenishmentIntervalSeconds,
        long startingCurrency) : base(id, id, "", null)
    {
        if (stockCapacityPerItem <= 0) throw new ArgumentOutOfRangeException(nameof(stockCapacityPerItem));
        if (replenishmentIntervalSeconds <= 0 || replenishmentIntervalSeconds > long.MaxValue / 60)
            throw new ArgumentOutOfRangeException(nameof(replenishmentIntervalSeconds));
        if (startingCurrency < 0) throw new ArgumentOutOfRangeException(nameof(startingCurrency));
        StockCapacityPerItem = stockCapacityPerItem;
        ReplenishmentIntervalSeconds = replenishmentIntervalSeconds;
        ReplenishmentIntervalTicks = checked(replenishmentIntervalSeconds * 60);
        StartingCurrency = startingCurrency;
    }
}
