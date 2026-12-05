using System.Buffers.Binary;
using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Tests.NetworkSystem;

public sealed class MiningHitCodecTests
{
    [Test]
    public void RoundTripRetainsSessionBatchAndNumericHitIdentitiesWithoutAllocations()
    {
        var session = Guid.NewGuid();
        var hits = new[] { new MiningHitEvent(300, 2, 4, 5, 6, 2, 9), new MiningHitEvent(330, 2, 4, 6, 7, 3, 10) };
        var decoded = new MiningHitEvent[hits.Length];
        var bytes = new byte[MiningHitCodec.HeaderBytes + hits.Length * MiningHitCodec.EventBytes];
        var valid = true;
        Run();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++) Run();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(valid, Is.True);
        Assert.That(decoded, Is.EqualTo(hits));
        Assert.That(allocated, Is.Zero);

        void Run()
        {
            MiningHitCodec.EncodeInto(session, 3, hits, bytes);
            valid &= MiningHitCodec.TryDecode(bytes, decoded, out var readSession, out var batch, out var count) &&
                readSession == session && batch == 3 && count == hits.Length;
        }
    }

    [Test]
    public void RejectsTruncatedAndMalformedEventsBeforeReturningAnyHits()
    {
        var hits = new[] { new MiningHitEvent(30, 2, 4, 5, 6, 2, 9) };
        var bytes = new byte[MiningHitCodec.HeaderBytes + MiningHitCodec.EventBytes];
        MiningHitCodec.EncodeInto(Guid.NewGuid(), 1, hits, bytes);
        for (var length = 0; length < bytes.Length; length++)
        {
            Assert.That(MiningHitCodec.TryDecode(bytes.AsSpan(0, length), hits, out _, out _, out var count), Is.False);
            Assert.That(count, Is.Zero);
        }
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(bytes.Length - 8), -1);
        Assert.That(MiningHitCodec.TryDecode(bytes, hits, out _, out _, out var invalidCount), Is.False);
        Assert.That(invalidCount, Is.Zero);
    }
}
