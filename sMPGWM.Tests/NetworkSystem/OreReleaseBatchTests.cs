using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ToolSystem;

namespace sMPGWM.Tests.NetworkSystem;

public sealed class OreReleaseBatchTests
{
    [TestCase(5, false, false, 200, 40)]
    [TestCase(10, false, false, 900, 90)]
    [TestCase(10, true, false, 873, 423)]
    [TestCase(10, true, true, 873, 774)]
    public void SimultaneousMiningPreservesEveryReleaseAtNetworkCadence(int players, bool mixedRocks,
        bool staggeredStarts, int individualCalls, int batchedCalls)
    {
        var laser = (MiningLaserItemDefinition)GameplayTestData.Load().Items.GetById("mining_laser_mk1");
        var random = new Random(100);
        var rocks = new AsteroidMiningState[players];
        var tools = new ToolRuntimeState[players];
        var starts = new int[players];
        for (var i = 0; i < players; i++)
        {
            rocks[i] = new AsteroidMiningState(i + 1, mixedRocks ? random.Next(200, 301) : 240,
                mixedRocks ? random.Next(50, 151) : 100);
            tools[i] = new ToolRuntimeState();
            starts[i] = staggeredStarts ? random.Next(30) : 0;
        }

        var session = Guid.NewGuid();
        var batch = new OreReleaseBatch();
        var received = new Vector2[OreReleaseBatch.Capacity];
        var expected = new List<Vector2>();
        var outstanding = players;
        var peerCount = players - 1;
        var calls = 0;
        var releases = 0;
        var peak = 0;
        var tick = 0;
        var miner = 0;
        for (; tick < 60 * SimulationTiming.StepsPerSecond && (outstanding > 0 || batch.Pending); tick++)
        {
            for (miner = 0; miner < players; miner++)
            {
                var rock = rocks[miner];
                var tool = tools[miner];
                if (tick < starts[miner] || !rock.Snapshot.Active || !tool.TryPulse(tick, laser.PulseInterval)) continue;
                var elapsed = (tool.NextPulseTick - tick) * SimulationTiming.DeltaSeconds;
                Assert.That(rock.Mine(laser.Impact, elapsed, laser.EfficiencyPercent, tick, Release), Is.True);
                if (!rock.Snapshot.Active) outstanding--;
            }
            if (tick % SimulationTiming.StepsPerNetworkTick != 0 || !batch.Pending) continue;
            var packet = batch.Take(session);
            Assert.That(OreReleaseBatch.TryDecode(packet, session, received, out var count), Is.True);
            Assert.That(count, Is.EqualTo(expected.Count));
            for (var i = 0; i < count; i++) Assert.That(received[i], Is.EqualTo(expected[i]));
            peak = Math.Max(peak, count * peerCount);
            calls += peerCount;
            expected.Clear();
        }
        TestContext.Out.WriteLine($"{players} miners over {tick} steps, {releases * peerCount} individual RPCs vs {calls} batched, peaks {peak} vs {peerCount}.");
        Assert.That(outstanding, Is.Zero);
        Assert.That(batch.Pending, Is.False);
        Assert.That(calls, Is.EqualTo(batchedCalls));
        Assert.That(releases * peerCount, Is.EqualTo(individualCalls));

        bool Release(int quantity)
        {
            var position = new Vector2(miner + .125f, -quantity * 1.75f);
            expected.Add(position);
            batch.Add(position);
            releases++;
            return true;
        }
    }

    [Test]
    public void MalformedOrForeignBatchIsRejectedAsAWhole()
    {
        var session = Guid.NewGuid();
        var batch = new OreReleaseBatch();
        batch.Add(Vector2.One);
        batch.Add(Vector2.Down);
        var packet = batch.Take(session).ToArray();
        var positions = new Vector2[OreReleaseBatch.Capacity];
        Assert.That(OreReleaseBatch.TryDecode(packet, Guid.NewGuid(), positions, out _), Is.False);
        Assert.That(OreReleaseBatch.TryDecode(packet, session, positions.AsSpan(0, 1), out _), Is.False);
        for (var size = 0; size < packet.Length; size++)
            Assert.That(OreReleaseBatch.TryDecode(packet.AsSpan(0, size), session, positions, out _), Is.False);
        Assert.That(OreReleaseBatch.TryDecode([..packet, 0], session, positions, out _), Is.False);
        batch.Add(Vector2.One);
        batch.Add(new Vector2(0, float.NaN));
        Assert.That(OreReleaseBatch.TryDecode(batch.Take(session), session, positions, out var count), Is.False);
        Assert.That(count, Is.Zero);
    }

    [Test]
    public void ClearAndRepeatedFullBatchesReuseStorageWithoutReplayingStalePositions()
    {
        var session = Guid.NewGuid();
        var batch = new OreReleaseBatch();
        var positions = new Vector2[OreReleaseBatch.Capacity];
        batch.Add(new Vector2(1, float.PositiveInfinity));
        batch.Clear();
        Assert.That(batch.Pending, Is.False);
        CheckRoundTrip();
        Assert.That(batch.Pending, Is.False);
        var start = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++) CheckRoundTrip();
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.That(bytes, Is.Zero);

        void CheckRoundTrip()
        {
            for (var i = 0; i < positions.Length; i++) batch.Add(new Vector2(float.MaxValue, i));
            if (!batch.Full || !OreReleaseBatch.TryDecode(batch.Take(session), session, positions, out var count) ||
                count != positions.Length || positions[0].X != float.MaxValue || positions[^1].Y != count - 1)
                throw new InvalidOperationException("Incomplete ore release batch.");
        }
    }
}
