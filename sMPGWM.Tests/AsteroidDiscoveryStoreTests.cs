using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Tests;

public sealed class AsteroidDiscoveryStoreTests
{
    [Test]
    public void DiscoveriesBelongToAccountsAndRemainStableAcrossRepeatedVisits()
    {
        var store = new AsteroidDiscoveryStore();
        Assert.That(store.Discover("account-a", 7), Is.True);
        Assert.That(store.Discover("account-a", 7), Is.False);
        Assert.That(store.Contains("account-b", 7), Is.False);
        Assert.That(store.Capture("account-a"), Is.EqualTo(new[] { 7 }));
        var copy = store.Capture("account-a");
        copy[0] = 8;
        Assert.That(store.Contains("account-a", 8), Is.False);
        store.Clear();
        Assert.That(store.Capture("account-a"), Is.Empty);
    }
}
