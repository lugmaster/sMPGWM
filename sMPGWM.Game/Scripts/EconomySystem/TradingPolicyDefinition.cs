using System;

namespace sMPGWM.Scripts.EconomySystem;

public sealed record TradingPolicyDefinition
{
    public int TraderSellBasisPoints { get; }
    public int TraderBuyBasisPoints { get; }

    public TradingPolicyDefinition(int traderSellBasisPoints, int traderBuyBasisPoints)
    {
        if (traderBuyBasisPoints <= 0 || traderBuyBasisPoints > traderSellBasisPoints || traderSellBasisPoints > 10000)
            throw new ArgumentException("Trading policy requires 0 < TraderBuyBasisPoints <= TraderSellBasisPoints <= 10000.");
        TraderSellBasisPoints = traderSellBasisPoints;
        TraderBuyBasisPoints = traderBuyBasisPoints;
    }
}
