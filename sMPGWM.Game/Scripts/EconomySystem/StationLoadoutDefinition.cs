using System;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.EconomySystem;

public sealed record StationLoadoutDefinition : GameplayDefinition
{
    public long RestockTargetPerItem { get; }
    public long ReplenishmentIntervalSeconds { get; }
    public long ReplenishmentIntervalTicks { get; }
    public long StartingCurrency { get; }

    public StationLoadoutDefinition(string id, long restockTargetPerItem, long replenishmentIntervalSeconds,
        long startingCurrency) : base(id, id, "", null)
    {
        if (restockTargetPerItem <= 0) throw new ArgumentOutOfRangeException(nameof(restockTargetPerItem));
        if (replenishmentIntervalSeconds <= 0 || replenishmentIntervalSeconds > long.MaxValue / 60)
            throw new ArgumentOutOfRangeException(nameof(replenishmentIntervalSeconds));
        if (startingCurrency < 0) throw new ArgumentOutOfRangeException(nameof(startingCurrency));
        RestockTargetPerItem = restockTargetPerItem;
        ReplenishmentIntervalSeconds = replenishmentIntervalSeconds;
        ReplenishmentIntervalTicks = checked(replenishmentIntervalSeconds * 60);
        StartingCurrency = startingCurrency;
    }
}
