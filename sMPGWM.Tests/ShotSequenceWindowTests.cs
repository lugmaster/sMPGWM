using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Tests;

public sealed class ShotSequenceWindowTests
{
    [Test]
    public void ReorderingIsAcceptedOncePerItemWithin64Sequences()
    {
        var window = new ShotSequenceWindow();
        Assert.That(window.Remember(1, 100, 1, 1), Is.True);
        Assert.That(window.Remember(1, 99, 1, 1), Is.True);
        Assert.That(window.Remember(1, 99, 1, 1), Is.False);
        Assert.That(window.Remember(1, 37, 1, 1), Is.True);
        Assert.That(window.Remember(1, 36, 1, 1), Is.False);
        Assert.That(window.Remember(2, 100, 1, 1), Is.True);
        Assert.That(window.Remember(1, 164, 2, 2), Is.True);
        Assert.That(window.Remember(1, 100, 2, 2), Is.False);
    }

    [Test]
    public void ReorderedEventsKeepTheNewestTickAndEachWindowRetainsItsExpiryPolicy()
    {
        var network = new sMPGWM.Scripts.NetworkSystem.ShotSequenceWindow();
        var session = Guid.NewGuid();
        network.Clear(session, 0);
        var effects = new ShotSequenceWindow();
        Assert.That(network.Accept(session, 1, 3, 10, 10), Is.True);
        Assert.That(network.Accept(session, 1, 1, 5, 10), Is.True);
        Assert.That(effects.Remember(1, 3, 10, 10), Is.True);
        Assert.That(effects.Remember(1, 1, 5, 10), Is.True);

        Assert.That(network.Accept(session, 1, 3, 130, 130), Is.False);
        Assert.That(network.Accept(session, 1, 3, 131, 131), Is.True);
        Assert.That(effects.Remember(2, 1, 190, 190), Is.True);
        Assert.That(effects.Remember(1, 3, 190, 190), Is.False);
        Assert.That(effects.Remember(3, 1, 191, 191), Is.True);
        Assert.That(effects.Remember(1, 3, 191, 191), Is.True);
    }

    [Test]
    public void ActiveIdentitiesCannotBeEvictedButExpiredIdentitiesRecycleIndefinitely()
    {
        var window = new ShotSequenceWindow();
        for (ulong item = 1; item <= ShotSequenceWindow.Capacity; item++)
            Assert.That(window.Remember(item, 1, 1, 1), Is.True);
        Assert.That(window.Remember(513, 1, 1, 1), Is.False);
        Assert.That(window.CapacityDrops, Is.EqualTo(1));
        Assert.That(window.Remember(1, 1, 1, 1), Is.False);
        for (var round = 1; round <= 20; round++)
        {
            var now = 1 + round * (ShotSequenceWindow.RetentionTicks + 1);
            for (ulong i = 1; i <= ShotSequenceWindow.Capacity; i++)
                Assert.That(window.Remember((ulong)(round * ShotSequenceWindow.Capacity) + i, 1, now, now), Is.True);
        }
        window.Clear();
        Assert.That(window.CapacityDrops, Is.Zero);
        Assert.That(window.Remember(1, 1, 1, 1), Is.True);
    }
}
