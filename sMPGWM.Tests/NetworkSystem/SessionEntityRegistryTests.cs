using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Tests.NetworkSystem;

public class SessionEntityRegistryTests
{
    [Test]
    public void RemovedEntityIndicesAreNotReusedUntilSessionReset()
    {
        var registry = new SessionEntityRegistry();
        var first = registry.GetOrAdd("first");
        Assert.That(registry.GetOrAdd("first"), Is.EqualTo(first));
        registry.Remove("first");
        Assert.That(registry.Resolve(first), Is.Null);
        Assert.That(registry.Find("first"), Is.Zero);
        var second = registry.GetOrAdd("second");
        Assert.That(second, Is.GreaterThan(first));
        Assert.That(registry.Resolve(second), Is.EqualTo("second"));
        registry.Clear();
        Assert.That(registry.GetOrAdd("third"), Is.EqualTo(first));
    }

    [Test]
    public void DuplicateRegistrationDoesNotCorruptEitherDirection()
    {
        var registry = new SessionEntityRegistry();
        registry.Register(10, "first");
        Assert.Throws<ArgumentException>(() => registry.Register(10, "second"));
        Assert.Throws<ArgumentException>(() => registry.Register(11, "first"));
        Assert.Throws<ArgumentException>(() => registry.Register(0, "second"));
        Assert.That(registry.Find("first"), Is.EqualTo(10));
        Assert.That(registry.Find("second"), Is.Zero);
        Assert.That(registry.Resolve(11), Is.Null);
        Assert.That(registry.GetOrAdd("second"), Is.EqualTo(11));
    }
}
