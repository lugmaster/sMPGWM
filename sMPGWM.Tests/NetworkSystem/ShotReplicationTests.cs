using Godot;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Tests.NetworkSystem;

public sealed class ShotReplicationTests
{
    private const int ProfileCount = 4;

    [TestCase(-5000000000L, 3)]
    [TestCase(7L, 15)]
    public void TurretEventsPreserveOwnerMountAndWorldSpaceMuzzle(long owner, int mount)
    {
        var shot = Shot(Guid.NewGuid()) with { Entity = AcceptedShot.TurretEntity - mount, Generation = owner, Muzzle = 1 };
        var bytes = ShotEventCodec.Encode([shot], ProfileCount);
        var received = new AcceptedShot[1];
        Assert.That(ShotEventCodec.TryDecode(bytes, received, ProfileCount, out var count), Is.True);
        Assert.That(count, Is.EqualTo(1));
        Assert.That(received[0], Is.EqualTo(shot));
        Assert.That(received[0].TurretIndex, Is.EqualTo(mount));
        Assert.That(received[0].TurretOwner, Is.EqualTo(owner));
        Assert.That(ShotEventCodec.IsValid(shot with { Entity = -17 }, ProfileCount), Is.False);
        Assert.That(ShotEventCodec.IsValid(shot with { Generation = 0 }, ProfileCount), Is.False);
        Assert.That(ShotEventCodec.IsValid(shot with { Generation = long.MinValue }, ProfileCount), Is.False);
        Assert.That(ShotEventCodec.IsValid(shot with { Generation = int.MaxValue + 1L }, ProfileCount), Is.False);
        Assert.That(ShotEventCodec.IsValid(shot with { Muzzle = 16 }, ProfileCount), Is.False);
    }

    [Test]
    public void PlasmaShotPreservesItsProfileAndShieldContact()
    {
        var profiles = GameplayTestData.Load().WeaponPresentations;
        var shot = Shot(Guid.NewGuid()) with { Profile = profiles.GetById("plasma_standard").Index };
        var bytes = ShotEventCodec.Encode([shot], profiles.All.Count);
        var received = new AcceptedShot[1];
        Assert.That(ShotEventCodec.TryDecode(bytes, received, profiles.All.Count, out var count), Is.True);
        Assert.That(count, Is.EqualTo(1));
        Assert.That(received[0], Is.EqualTo(shot));
    }

    [Test]
    public void PreparedShotCodecStorageDoesNotAllocateDuringRepeatedBatches()
    {
        var shots = new[] { Shot(Guid.NewGuid()) };
        var decoded = new AcceptedShot[1];
        var bytes = new byte[ShotEventCodec.HeaderBytes + ShotEventCodec.EventBytes];
        for (var i = 0; i < 100; i++)
        {
            ShotEventCodec.EncodeInto(shots, bytes, ProfileCount);
            ShotEventCodec.TryDecode(bytes, decoded, ProfileCount, out _);
        }
        var before = GC.GetAllocatedBytesForCurrentThread();
        var valid = true;
        for (var i = 0; i < 1000; i++)
        {
            ShotEventCodec.EncodeInto(shots, bytes, ProfileCount);
            valid &= ShotEventCodec.TryDecode(bytes, decoded, ProfileCount, out var count) && count == 1;
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(valid, Is.True);
        Assert.That(allocated, Is.Zero);
        Assert.That(decoded, Is.EqualTo(shots));
    }

    private static AcceptedShot Shot(Guid session, long sequence = 1) => new(session, 10, 123, 2, 1, sequence,
        1, 0, Vector2.Zero, new Vector2(10, 20), Vector2.Up, true, true)
        { TargetContact = true, ShieldImpact = new(7, new(-8.5f, 4)) { Revision = sequence + 100 } };

    [Test]
    public void ExactMaximumBatchPreservesIndependentShieldContactAndFitsBudget()
    {
        var session = Guid.NewGuid();
        var source = new AcceptedShot[ShotEventCodec.MaxEvents];
        for (var i = 0; i < source.Length; i++) source[i] = Shot(session, i + 1);
        source[0] = source[0] with { ShieldContact = false, ShieldImpact = default };
        source[1] = source[1] with { TargetContact = false, ShieldContact = false, ShieldImpact = default };
        var bytes = ShotEventCodec.Encode(source, ProfileCount);
        Assert.That(bytes.Length, Is.EqualTo(1135));
        Assert.That(bytes.Length, Is.LessThanOrEqualTo(ShotEventCodec.MaxBytes));
        var destination = new AcceptedShot[source.Length];
        Assert.That(ShotEventCodec.TryDecode(bytes, destination, ProfileCount, out var count), Is.True);
        Assert.That(count, Is.EqualTo(source.Length));
        Assert.That(destination, Is.EqualTo(source));
        var manyFixtures = ShotEventCodec.Encode(new[] { source[0] with { Muzzle = 1000 } }, ProfileCount);
        Assert.That(ShotEventCodec.TryDecode(manyFixtures, destination, ProfileCount, out _), Is.True);
        Assert.That(destination[0].Muzzle, Is.EqualTo(1000));
        Assert.That(ShotEventCodec.TryDecode(bytes.AsSpan(0, bytes.Length - 1), destination, ProfileCount, out _), Is.False);
        Assert.That(ShotEventCodec.TryDecode(new byte[1201], destination, ProfileCount, out _), Is.False);
    }

    [TestCase(1)]
    [TestCase(3)]
    [TestCase(256)]
    public void ProfileMustFitTheReceivingCatalogueAndTheWireByte(int profileCount)
    {
        var shot = Shot(Guid.NewGuid()) with { Profile = profileCount - 1 };
        var bytes = ShotEventCodec.Encode(new[] { shot }, profileCount);
        var destination = new AcceptedShot[1];
        Assert.That(ShotEventCodec.TryDecode(bytes, destination, profileCount, out var count), Is.True);
        Assert.That(count, Is.EqualTo(1));
        Assert.That(destination[0], Is.EqualTo(shot));
        Assert.That(ShotEventCodec.TryDecode(bytes, destination, profileCount - 1, out count), Is.False);
        Assert.That(count, Is.Zero);
        Assert.Throws<ArgumentException>(() => ShotEventCodec.Encode(new[] { shot with { Profile = profileCount } }, profileCount));
        Assert.That(ShotEventCodec.IsValid(shot, 257), Is.False);
    }

    [Test]
    public void WholeBatchRejectsInvalidGeometryFlagsIdentityAndReferences()
    {
        var shot = Shot(Guid.NewGuid());
        Assert.That(ShotEventCodec.IsValid(shot with { Origin = new Vector2(float.NaN, 0) }, ProfileCount), Is.False);
        Assert.That(ShotEventCodec.IsValid(shot with { Normal = Vector2.Zero }, ProfileCount), Is.False);
        Assert.That(ShotEventCodec.IsValid(shot with { Hit = false }, ProfileCount), Is.False);
        Assert.That(ShotEventCodec.IsValid(shot with { Hit = false, ShieldContact = false, ShieldImpact = default }, ProfileCount), Is.False);
        Assert.That(ShotEventCodec.IsValid(shot with { ShieldContact = false }, ProfileCount), Is.False);
        Assert.That(ShotEventCodec.IsValid(shot with { ShieldImpact = new(-1, default) }, ProfileCount), Is.False);
        Assert.That(ShotEventCodec.IsValid(shot with { ShieldImpact = new(7, new(float.NaN, 1)) }, ProfileCount), Is.False);
        Assert.That(ShotEventCodec.IsValid(shot with { ShieldImpact = shot.ShieldImpact with { Revision = -1 } }, ProfileCount), Is.False);
        Assert.That(ShotEventCodec.IsValid(shot with { ShieldImpact = default }, ProfileCount), Is.True);
        Assert.That(ShotEventCodec.IsValid(shot with { Entity = 0 }, ProfileCount), Is.False);
        Assert.That(ShotEventCodec.IsValid(shot with { Item = ulong.MaxValue }, ProfileCount), Is.False);
        Assert.That(ShotEventCodec.IsValid(shot with { Profile = -1 }, ProfileCount), Is.False);
        var bytes = ShotEventCodec.Encode(new[] { shot, shot with { Sequence = 2 } }, ProfileCount);
        bytes[^1] |= 8;
        Assert.That(ShotEventCodec.TryDecode(bytes, new AcceptedShot[2], ProfileCount, out var count), Is.False);
        Assert.That(count, Is.Zero);
    }

    [Test]
    public void SequenceWindowAllowsReorderingAndIndependentItemsButRejectsReplayAndOldSession()
    {
        var codec = new sMPGWM.Tests.MovementSystem.MovementCodecFixture();
        var window = new ShotSequenceWindow(); var session = Guid.NewGuid();
        window.Clear(session, 10);
        Assert.That(window.Accept(session, 1, 1, 10, 20), Is.False);
        Assert.That(window.Accept(session, 1, 3, 20, 20), Is.True);
        Assert.That(window.Accept(session, 1, 1, 19, 20), Is.True);
        Assert.That(window.Accept(session, 1, 1, 19, 20), Is.False);
        Assert.That(window.Accept(session, 2, 1, 19, 20), Is.True);
        Assert.That(window.Accept(Guid.NewGuid(), 2, 2, 20, 20), Is.False);
        Assert.That(window.Accept(session, 1, 70, 20, 20), Is.True);
        Assert.That(window.Accept(session, 1, 2, 19, 20), Is.False);
        window.Clear(session, 20);
        Assert.That(window.Accept(session, 1, 71, 20, 21), Is.False);
        Assert.That(window.Accept(session, 1, 72, 21, 21), Is.True);
    }

    [Test]
    public void ExpiryReclaimsIdentityCapacityWithoutReplayingExpiredEvents()
    {
        var codec = new sMPGWM.Tests.MovementSystem.MovementCodecFixture();
        var window = new ShotSequenceWindow(); var session = Guid.NewGuid(); window.Clear(session, 0);
        for (ulong i = 1; i <= ShotSequenceWindow.Capacity; i++) Assert.That(window.Accept(session, i, 1, 10, 10), Is.True);
        Assert.That(window.Accept(session, 9000, 1, 10, 10), Is.False);
        Assert.That(window.CapacityDrops, Is.EqualTo(1));
        Assert.That(window.Accept(session, 9000, 1, 200, 200), Is.True);
        Assert.That(window.Accept(session, 1, 1, 10, 200), Is.False);
    }

    [Test]
    public void HeldFireRequiresFreshReleaseAndExpiresWithoutInput()
    {
        var codec = new sMPGWM.Tests.MovementSystem.MovementCodecFixture();
        var queue = new CommandQueue();
        var fire = new ShipInputState(Vector2.Right, 0, false, false, false, true, 3, 7);
        Assert.That(queue.Accept(new(1, fire), 0), Is.True);
        Assert.That(queue.Consume(1).FireMask, Is.Zero);
        queue.Accept(new(2, fire with { FireMask = 0 }), 1); queue.Consume(2);
        queue.Accept(new(3, fire), 2);
        Assert.That(queue.Consume(3).FireMask, Is.EqualTo(3));
        Assert.That(queue.Consume(10).FireMask, Is.Zero);
        queue.Accept(new(11, fire), 10);
        Assert.That(queue.Consume(11).FireMask, Is.Zero);
    }

    [Test]
    public void RecoveryCannotBeRearmedByReleasedCommandsAlreadyInFlight()
    {
        var codec = new sMPGWM.Tests.MovementSystem.MovementCodecFixture();
        var queue = new CommandQueue(32);
        var fire = new ShipInputState(Vector2.Zero, 0, false, false, false, true, 1, 1);
        queue.Accept(new(1, default), 0); queue.Consume(1);
        queue.Accept(new(2, fire), 1);
        Assert.That(queue.Consume(2).FireMask, Is.Zero);
        queue.Accept(new(33, default), 32); queue.Consume(33);
        queue.Accept(new(34, fire), 33);
        Assert.That(queue.Consume(34).FireMask, Is.EqualTo(1));
    }

    [Test]
    public void SixRedundantCommandsAndTenShipSnapshotHaveExactBounds()
    {
        var codec = new sMPGWM.Tests.MovementSystem.MovementCodecFixture();
        var session = Guid.NewGuid(); var entity = Guid.NewGuid().ToString("N");
        var input = new ShipInputState(Vector2.Zero, 0, false, false, false, true, 3, 42);
        var commands = new MovementCommand[MovementWire.MaxCommands];
        for (var i = 0; i < commands.Length; i++) commands[i] = new(i + 1, input);
        var bytes = codec.Commands(session, entity, 1, commands);
        Assert.That(bytes.Length, Is.EqualTo(257));
        Assert.That(codec.ReadCommands(bytes, out _, out _, out _, out var decoded), Is.True);
        Assert.That(decoded, Is.EqualTo(commands));
        Assert.That(MovementWire.Valid(input with { FireMask = 4 }), Is.False);
        Assert.That(MovementWire.Valid(input with { WeaponRevision = -1 }), Is.False);
        var samples = new MovementSample[10];
        for (var i = 0; i < samples.Length; i++) samples[i] = new(i + 1, Guid.NewGuid().ToString("N"), 1, 0,
            Vector2.Zero, 0, Vector2.Zero, input, 1);
        Assert.That(codec.Snapshot(session, 2, samples).Length, Is.EqualTo(1105));
    }
}
