using Godot;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Tests.NetworkSystem;

public sealed class ProjectileReplicationTests
{
    private const int Profiles = 3;

    private static ProjectileEvent Launch(Guid session, long sequence = 1) =>
        new(session, 100, 11, sequence, 23, 12, 4, 2, new(5, 6), new(800, 0), 59.75, new(5, 6), default,
            false, ProjectileEventKind.Launch);

    private static ProjectileEvent End(Guid session, long sequence = 1) =>
        new(session, 121, 11, sequence, 23, 12, 0, 2, default, default, 0, new(275, 6), Vector2.Left,
            true, ProjectileEventKind.Impact)
            { TargetContact = true, ShieldImpact = new(19, new(-26, 3.25f)) { Revision = sequence + 200 } };

    [TestCase(true, 1147)]
    [TestCase(false, 1150)]
    public void FullBatchesFitTheRealtimeBudgetAndRejectPartialOrMalformedRows(bool launch, int length)
    {
        var session = Guid.NewGuid();
        var source = new ProjectileEvent[launch ? ProjectileEventCodec.MaxFlights : ProjectileEventCodec.MaxTerminals];
        for (var i = 0; i < source.Length; i++)
            source[i] = launch ? Launch(session, i + 1) : End(session, i + 1);
        if (!launch)
        {
            source[0] = source[0] with
                { Kind = ProjectileEventKind.Expire, Normal = default, TargetContact = false, ShieldContact = false, ShieldImpact = default, Entity = 0 };
            source[1] = source[1] with { ShieldContact = false, ShieldImpact = default };
            source[2] = source[2] with { TargetContact = false, ShieldContact = false, ShieldImpact = default };
        }
        var buffer = new byte[length];
        ProjectileEventCodec.EncodeInto(session, ProjectileEventCodec.Live, source, buffer, Profiles);
        var decoded = new ProjectileEvent[source.Length];
        Assert.That(ProjectileEventCodec.TryDecode(buffer, decoded, Profiles, out var identity, out var cutoff, out var count), Is.True);
        Assert.That(identity, Is.EqualTo(session));
        Assert.That(cutoff, Is.EqualTo(ProjectileEventCodec.Live));
        Assert.That(count, Is.EqualTo(source.Length));
        Assert.That(decoded, Is.EqualTo(source));
        Assert.That(ProjectileEventCodec.TryDecode(buffer.AsSpan(0, length - 1), decoded, Profiles, out _, out _, out _), Is.False);
        Assert.That(ProjectileEventCodec.TryDecode(buffer, decoded.AsSpan(1), Profiles, out _, out _, out _), Is.False);
        Assert.That(ProjectileEventCodec.TryDecode(buffer, decoded, Profiles - 1, out _, out _, out _), Is.False);
        Assert.That(ProjectileEventCodec.TryDecode(new byte[1201], decoded, Profiles, out _, out _, out _), Is.False);
        if (launch) buffer[^ProjectileEventCodec.FlightBytes] = 255;
        else buffer[^1] |= 4;
        Assert.That(ProjectileEventCodec.TryDecode(buffer, decoded, Profiles, out _, out _, out count), Is.False);
        Assert.That(count, Is.Zero);
    }

    [Test]
    public void RejectsInvalidGeometryIdentityAndContradictoryOutcomes()
    {
        var flight = Launch(Guid.NewGuid());
        var hit = End(flight.Session);
        foreach (var value in new[]
        {
            flight with { Session = Guid.Empty }, flight with { Item = 0 }, flight with { Sequence = -1 },
            flight with { Entity = 0 }, flight with { Muzzle = -1 }, flight with { Generation = -1 },
            flight with { Origin = new(float.NaN, 0) }, flight with { Velocity = default },
            flight with { Velocity = new(1e20f, 0) }, flight with { Velocity = new(0, 1e-30f) },
            flight with { DurationTicks = double.NaN }, flight with { DurationTicks = double.PositiveInfinity },
            flight with { DurationTicks = -1 }, flight with { ShieldContact = true }, flight with { TargetContact = true },
            flight with { ShieldImpact = hit.ShieldImpact }, hit with { ShieldContact = false },
            hit with { ShieldImpact = new(0, Vector2.One) }, hit with { ShieldImpact = new(1, new(0, float.NaN)) },
            hit with { ShieldImpact = hit.ShieldImpact with { Revision = -1 } },
            hit with { Normal = default }, hit with { Position = new(float.PositiveInfinity, 0) },
            hit with { Kind = ProjectileEventKind.Expire, Normal = default },
            hit with { Kind = ProjectileEventKind.Expire, Normal = default, ShieldContact = false, ShieldImpact = default }
        }) Assert.That(ProjectileEventCodec.IsValid(value, Profiles), Is.False, value.ToString());
    }

    [Test]
    public void AbilityLaunchHasAnIndependentNumericIdentityAndNoWeaponFixture()
    {
        var session = Guid.NewGuid();
        var launch = Launch(session) with { Item = ProjectileEvent.AbilityFlag | 12, Muzzle = 0 };
        var bytes = new byte[ProjectileEventCodec.HeaderBytes + ProjectileEventCodec.FlightBytes];
        var decoded = new ProjectileEvent[1];
        ProjectileEventCodec.EncodeInto(session, ProjectileEventCodec.Live, [launch], bytes, Profiles);
        Assert.That(ProjectileEventCodec.TryDecode(bytes, decoded, Profiles, out _, out _, out _), Is.True);
        Assert.That(decoded[0], Is.EqualTo(launch));
        Assert.That(decoded[0].IsAbility, Is.True);
        Assert.That(ProjectileEventCodec.IsValid(launch with { Sequence = 2 }, Profiles), Is.False);
        Assert.That(ProjectileEventCodec.IsValid(launch with { Item = ProjectileEvent.AbilityFlag }, Profiles), Is.False);
        Assert.That(ProjectileEventCodec.IsValid(launch with { Muzzle = 1 }, Profiles), Is.False);
    }

    [Test]
    public void BaselineOnlyEncodesLiveFlightsAndSupportsAnEmptySnapshot()
    {
        var session = Guid.NewGuid();
        var snapshot = Launch(session) with { Kind = ProjectileEventKind.Baseline, Entity = 0 };
        var bytes = new byte[ProjectileEventCodec.HeaderBytes + ProjectileEventCodec.FlightBytes];
        var decoded = new ProjectileEvent[1];
        ProjectileEventCodec.EncodeInto(session, 159, [snapshot], bytes, Profiles);
        Assert.That(ProjectileEventCodec.TryDecode(bytes, decoded, Profiles, out _, out var cutoff, out var count), Is.True);
        Assert.That(count, Is.EqualTo(1));
        Assert.That(cutoff, Is.EqualTo(159));
        Assert.That(decoded[0], Is.EqualTo(snapshot));
        Assert.Throws<ArgumentException>(() => ProjectileEventCodec.EncodeInto(session, 99, [snapshot], bytes, Profiles));
        Assert.Throws<ArgumentException>(() => ProjectileEventCodec.EncodeInto(session, 160, [snapshot], bytes, Profiles));
        Assert.Throws<ArgumentException>(() => ProjectileEventCodec.EncodeInto(session, 120, [Launch(session)], bytes, Profiles));
        Assert.Throws<ArgumentException>(() => ProjectileEventCodec.EncodeInto(session, ProjectileEventCodec.Live, [snapshot], bytes, Profiles));
        var empty = new byte[ProjectileEventCodec.HeaderBytes];
        ProjectileEventCodec.EncodeInto(session, 160, [], empty, Profiles);
        Assert.That(ProjectileEventCodec.TryDecode(empty, decoded, Profiles, out _, out cutoff, out count), Is.True);
        Assert.That(cutoff, Is.EqualTo(160));
        Assert.That(count, Is.Zero);
    }

    [Test]
    public void JoinAndRecoveryReplacePendingStateAndSuppressReplayedMuzzles()
    {
        var session = Guid.NewGuid();
        var queue = new ProjectileEventQueue();
        queue.Clear(session, 75);
        var launch = Launch(session);
        var active = launch with { Kind = ProjectileEventKind.Baseline };
        var delivered = new List<ProjectileEvent>();
        void Present(ProjectileEvent value, ShipController? ship, double tick) => delivered.Add(value);
        queue.Enqueue(launch, null, 100);
        Assert.That(queue.BeginBaseline(session, 110), Is.True);
        queue.Enqueue(active, null, 112);
        queue.Enqueue(launch, null, 112);
        queue.Enqueue(End(session) with { Tick = 110 }, null, 112);
        Assert.That(queue.BeginBaseline(session, 110), Is.True);
        queue.Enqueue(active, null, 112);
        queue.Present(112, 110, Present);
        Assert.That(delivered, Is.EqualTo(new[] { active }));
        queue.Enqueue(End(session), null, 121);
        queue.Clear(session, 120);
        Assert.That(queue.BeginBaseline(session, 110), Is.False);
        Assert.That(queue.BeginBaseline(Guid.NewGuid(), 130), Is.False);
        Assert.That(queue.BeginBaseline(session, 120), Is.True);
        queue.Enqueue(active, null, 120);
        queue.Enqueue(End(session), null, 121);
        queue.Present(124, 120, Present);
        queue.Present(125, 121, Present);
        Assert.That(delivered, Is.EqualTo(new[] { active, active, End(session) }));
    }

    [Test]
    public void CourseUpdatesUseFlightPacketsAndLeaveBothLaunchAndImpactIdentitiesIntact()
    {
        var session = Guid.NewGuid();
        var launch = Launch(session);
        var correction = launch with
        {
            Kind = ProjectileEventKind.Correction, Tick = 104, Origin = new(58, 8), Position = new(58, 8),
            Velocity = new(795, 75), DurationTicks = launch.DurationTicks - 4
        };
        var next = correction with { Tick = 108, DurationTicks = correction.DurationTicks - 4, Entity = 0 };
        var batch = new[] { launch, correction, next };
        var bytes = new byte[ProjectileEventCodec.HeaderBytes + batch.Length * ProjectileEventCodec.FlightBytes];
        ProjectileEventCodec.EncodeInto(session, ProjectileEventCodec.Live, batch, bytes, Profiles);
        var decoded = new ProjectileEvent[batch.Length];
        Assert.That(ProjectileEventCodec.TryDecode(bytes, decoded, Profiles, out _, out _, out _), Is.True);
        Assert.That(decoded, Is.EqualTo(batch));
        var queue = new ProjectileEventQueue();
        queue.Clear(session, 99);
        foreach (var value in decoded) queue.Enqueue(value, null, 109);
        queue.Enqueue(launch, null, 109);
        queue.Enqueue(End(session), null, 121);
        var delivered = new List<ProjectileEvent>();
        queue.Present(121, 121, (value, _, _) => delivered.Add(value));
        Assert.That(delivered, Is.EqualTo(new[] { launch, correction, next, End(session) }));
        Assert.Throws<ArgumentException>(() => ProjectileEventCodec.EncodeInto(session, 109, batch, bytes, Profiles));
    }

    [Test]
    public void LateOrMissingLaunchDoesNotLoseImpactOrResurrectTheDummy()
    {
        var session = Guid.NewGuid();
        var queue = new ProjectileEventQueue();
        queue.Clear(session, 0);
        var delivered = new List<ProjectileEvent>();
        void Present(ProjectileEvent value, ShipController? ship, double tick) => delivered.Add(value);
        queue.Enqueue(Launch(Guid.NewGuid()), null, 102);
        queue.Enqueue(Launch(session), null, 102);
        queue.Enqueue(Launch(session), null, 102);
        queue.Present(102, 99, Present);
        Assert.That(delivered, Is.Empty);
        queue.Present(103, 100, Present);
        Assert.That(delivered, Is.EqualTo(new[] { Launch(session) }));
        var late = End(session) with { Tick = 159, Entity = 0 };
        queue.Enqueue(late, null, 165);
        queue.Enqueue(late, null, 165);
        queue.Enqueue(End(session, 3), null, 165);
        queue.Enqueue(Launch(session, 3), null, 165);
        queue.Enqueue(Launch(session, 2), null, 165);
        queue.Present(165, 161, Present);
        Assert.That(delivered, Is.EqualTo(new[] { Launch(session), late, End(session, 3) }));
        queue.Clear(session, 0);
        delivered.Clear();
        queue.Enqueue(End(session), null, 121);
        queue.Enqueue(Launch(session), null, 121);
        queue.Present(123, 121, Present);
        Assert.That(delivered, Is.EqualTo(new[] { End(session) }));
    }

    [TestCase(5)]
    [TestCase(10)]
    public void SimultaneousHeavyLaunchesAndTerminationsReusePreparedStorage(int players)
    {
        var session = Guid.NewGuid();
        var count = players * 3;
        var launches = new ProjectileEvent[count];
        var impacts = new ProjectileEvent[count];
        var decoded = new ProjectileEvent[ProjectileEventCodec.MaxEvents];
        var queue = new ProjectileEventQueue();
        queue.Clear(session, 0);
        var delivered = 0;
        Action<ProjectileEvent, ShipController?, double> present = (_, _, _) => delivered++;
        var launchBuffers = PrepareBuffers(ProjectileEventCodec.MaxFlights, ProjectileEventCodec.FlightBytes);
        var impactBuffers = PrepareBuffers(ProjectileEventCodec.MaxTerminals, ProjectileEventCodec.TerminalBytes);
        void Send(ProjectileEvent[] values, byte[][] buffers, long tick)
        {
            for (var i = 0; i < values.Length;)
            {
                var size = Math.Min(buffers.Length - 1, values.Length - i);
                var bytes = buffers[size];
                ProjectileEventCodec.EncodeInto(session, ProjectileEventCodec.Live, values.AsSpan(i, size), bytes, Profiles);
                if (!ProjectileEventCodec.TryDecode(bytes, decoded, Profiles, out _, out _, out var decodedCount))
                    throw new InvalidOperationException();
                for (var j = 0; j < decodedCount; j++) queue.Enqueue(decoded[j], null, tick);
                i += size;
            }
            queue.Present(tick, tick, present);
        }
        void Burst(int sequence)
        {
            var tick = sequence * 60L;
            for (var i = 0; i < count; i++)
            {
                launches[i] = Launch(session, sequence) with { Tick = tick, Entity = i / 3 + 1, Item = (ulong)i + 1 };
                impacts[i] = End(session, sequence) with { Tick = tick + 21, Entity = i / 3 + 1, Item = (ulong)i + 1 };
            }
            Send(launches, launchBuffers, tick);
            Send(impacts, impactBuffers, tick + 21);
        }
        for (var i = 1; i <= 100; i++) Burst(i);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 101; i <= 1100; i++) Burst(i);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(allocated, Is.Zero);
        Assert.That(queue.HighWater, Is.EqualTo(count));
        Assert.That(queue.Drops, Is.Zero);
        Assert.That(delivered, Is.EqualTo(1100 * count * 2));
    }

    [Test]
    public void FullPoolBaselineAndImmediateTerminationsFitWithoutDroppingEvents()
    {
        var session = Guid.NewGuid();
        var queue = new ProjectileEventQueue();
        queue.Clear(session, 120);
        for (ulong item = 1; item <= ProjectilePool.Capacity; item++)
            queue.Enqueue(Launch(session) with { Item = item, Kind = ProjectileEventKind.Baseline }, null, 120);
        for (ulong item = 1; item <= ProjectilePool.Capacity; item++)
            queue.Enqueue(End(session) with { Item = item }, null, 121);
        var delivered = 0;
        queue.Present(125, 121, (_, _, _) => delivered++);
        Assert.That(delivered, Is.EqualTo(2 * ProjectilePool.Capacity));
        Assert.That(queue.Drops, Is.Zero);
        Assert.That(queue.HighWater, Is.EqualTo(delivered));
    }

    private static byte[][] PrepareBuffers(int count, int stride)
    {
        var result = new byte[count + 1][];
        for (var i = 1; i <= count; i++) result[i] = new byte[ProjectileEventCodec.HeaderBytes + i * stride];
        return result;
    }
}
