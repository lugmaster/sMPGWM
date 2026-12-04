using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.EconomySystem;

public sealed class ResourcePricingTests
{
    [TestCase(20, 10000, 7000, 20, 14)]
    [TestCase(1, 1, 1, 1, 1)]
    [TestCase(7, 3333, 2222, 3, 1)]
    public void QuotesRoundPerUnitAndSplittingDoesNotChangeTotals(long value, int sell, int buy, long purchase, long sale)
    {
        var resource = Resource(value);
        var policy = new TradingPolicyDefinition(sell, buy);
        Assert.Multiple(() =>
        {
            Assert.That(ResourcePricing.PurchaseUnitPrice(resource, policy), Is.EqualTo(purchase));
            Assert.That(ResourcePricing.SaleUnitPrice(resource, policy), Is.EqualTo(sale));
            Assert.That(ResourcePricing.Total(purchase, 7), Is.EqualTo(ResourcePricing.Total(purchase, 3) + ResourcePricing.Total(purchase, 4)));
        });
    }

    [Test]
    public void MaximumBaseValueCanBePricedWithoutOverflowButOversizedTotalsFail()
    {
        var resource = Resource(ResourcePricing.MaxBaseValue);
        var policy = new TradingPolicyDefinition(10000, 7000);
        Assert.That(ResourcePricing.PurchaseUnitPrice(resource, policy), Is.EqualTo(ResourcePricing.MaxBaseValue));
        Assert.Throws<OverflowException>(() => ResourcePricing.Total(ResourcePricing.MaxBaseValue, 10001));
        Assert.Throws<ArgumentOutOfRangeException>(() => ResourcePricing.PurchaseUnitPrice(Resource(long.MaxValue), policy));
        Assert.Throws<ArgumentOutOfRangeException>(() => ResourcePricing.Total(20, 0));
    }

    [TestCase(10001, 7000)]
    [TestCase(5000, 7000)]
    [TestCase(10000, 0)]
    public void InvalidPoliciesAreRejected(int sell, int buy) =>
        Assert.Throws<ArgumentException>(() => new TradingPolicyDefinition(sell, buy));

    private static ResourceItemDefinition Resource(long value) =>
        new("iron", "Iron", "Resource", "", true, 25, null!) { BaseValue = value, Mass = 1, CategoryId = "resource" };
}
