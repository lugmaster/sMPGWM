using Godot;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class HostScanSubscriptionsTests
{
    [Test]
    public void HostRateLimitsTargetChangesButAcceptsCancellationAndResetOnDeparture()
    {
        using var context = new TestWorldContext();
        var observer = context.GameWorld.SpawnEntity(new(new string('1', 32), "fighter", Vector2.Zero, 0, Vector2.Zero));
        var target = context.GameWorld.SpawnEntity(new(new string('2', 32), "fighter", Vector2.Zero, 0, Vector2.Zero));
        var subscriptions = new HostScanSubscriptions();
        Assert.That(subscriptions.TrySubscribe(2, 2, 1, 1, 2, observer, target, 100, out var accepted), Is.True);
        Assert.That(subscriptions.TrySubscribe(2, 1, 1, 1, 0, observer, null, 200, out _), Is.False);
        Assert.That(subscriptions.TrySubscribe(2, 3, 1, 1, 2, observer, target, 120, out _), Is.False);
        Assert.That(accepted.Identity, Is.EqualTo(2));
        Assert.That(accepted.Target, Is.SameAs(target));
        Assert.That(subscriptions.TrySubscribe(2, 3, 1, 1, 2, observer, target, 130, out _), Is.True);
        Assert.That(subscriptions.TrySubscribe(2, 4, 1, 1, 0, observer, null, 131, out _), Is.True);
        Assert.That(accepted.Target, Is.Null);
        subscriptions.Remove(2);
        Assert.That(subscriptions.TrySubscribe(2, 1, 1, 1, 2, observer, target, 132, out _), Is.True);
    }
}
