using System;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.EconomySystem;

public static class ResourcePricing
{
    public const long MaxBaseValue = long.MaxValue / 10000;

    public static long PurchaseUnitPrice(ResourceItemDefinition resource, TradingPolicyDefinition policy)
    {
        var product = Product(resource, policy.TraderSellBasisPoints);
        return product / 10000 + (product % 10000 == 0 ? 0 : 1);
    }

    public static long SaleUnitPrice(ResourceItemDefinition resource, TradingPolicyDefinition policy) =>
        Math.Max(1, Product(resource, policy.TraderBuyBasisPoints) / 10000);

    public static long Total(long unitPrice, long quantity)
    {
        if (unitPrice <= 0 || quantity <= 0) throw new ArgumentOutOfRangeException(nameof(quantity));
        return checked(unitPrice * quantity);
    }

    private static long Product(ResourceItemDefinition resource, int basisPoints)
    {
        if (resource.BaseValue is <= 0 or > MaxBaseValue)
            throw new ArgumentOutOfRangeException(nameof(resource), "BaseValue is outside supported pricing bounds.");
        return checked(resource.BaseValue * basisPoints);
    }
}
