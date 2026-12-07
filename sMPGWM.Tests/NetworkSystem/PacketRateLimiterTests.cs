using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Tests.NetworkSystem;

public sealed class PacketRateLimiterTests
{
    [Test]
    public void JitterBurstIsAcceptedButSustainedFloodIsBounded()
    {
        var limiter = new PacketRateLimiter();
        for (var i = 0; i < 6; i++) Assert.That(limiter.TryAccept(100), Is.True);
        for (var i = 0; i < 100; i++) Assert.That(limiter.TryAccept(100), Is.False);
        Assert.That(limiter.TryAccept(107), Is.False);
        Assert.That(limiter.TryAccept(108), Is.True);
        Assert.That(limiter.TryAccept(108), Is.False);
        Assert.That(limiter.TryAccept(116), Is.True);
    }

    [Test]
    public void IdleTimeCannotBuildAnUnboundedBurst()
    {
        var limiter = new PacketRateLimiter();
        Assert.That(limiter.TryAccept(0), Is.True);
        for (var i = 0; i < 6; i++) Assert.That(limiter.TryAccept(ulong.MaxValue), Is.True);
        Assert.That(limiter.TryAccept(ulong.MaxValue), Is.False);
        Assert.That(limiter.TryAccept(1), Is.False);
    }

    [Test]
    public void PeriodicTrafficAndJitterAllocateNothingAfterConstruction()
    {
        var limiter = new PacketRateLimiter();
        for (var tick = 0UL; tick < 1000; tick++) limiter.TryAccept(tick * 33);
        var accepted = true;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var tick = 1000UL; tick < 61000; tick++)
        {
            accepted &= limiter.TryAccept(tick * 33);
            accepted &= limiter.TryAccept(tick * 33);
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(accepted, Is.True);
        Assert.That(allocated, Is.Zero);
    }
}
