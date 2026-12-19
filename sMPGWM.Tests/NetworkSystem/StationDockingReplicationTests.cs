using Godot;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;
using Array = Godot.Collections.Array;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class StationDockingReplicationTests
{
    [Test]
    public void PositionalScalarRowsRoundTripEveryPhaseAndReleasedIdentity()
    {
        foreach (var phase in new[] { StationDockingPhase.Undocked, StationDockingPhase.Landing, StationDockingPhase.Docked })
        {
            var state = new StationDockingState(7, 3, 5, 2, phase, 3005, 10, new Vector2(12, -14), 1);
            using var row = StationDockingCodec.Encode(4, state);
            Assert.That(row.Count, Is.EqualTo(StationDockingCodec.FieldCount));
            foreach (var value in row) Assert.That(value.VariantType, Is.AnyOf(Variant.Type.Int, Variant.Type.Float));
            Assert.That(StationDockingCodec.TryDecode(row, out var entity, out var decoded), Is.True);
            Assert.That(entity, Is.EqualTo(4));
            Assert.That(decoded, Is.EqualTo(state));
        }
        var released = StationDockingState.Empty with { Revision = 8, ReservationId = 3 };
        using var releaseRow = StationDockingCodec.Encode(4, released);
        Assert.That(StationDockingCodec.TryDecode(releaseRow, out _, out var release), Is.True);
        Assert.That(release, Is.EqualTo(released));
    }

    [Test]
    public void MalformedAndImpossibleRowsAreRejected()
    {
        var state = new StationDockingState(1, 1, 1, 0, StationDockingPhase.Landing, 3000, 3, Vector2.One, 1);
        using var original = StationDockingCodec.Encode(1, state);
        foreach (var index in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 10 })
        {
            using var invalid = original.Duplicate();
            invalid[index] = "1";
            Assert.That(StationDockingCodec.TryDecode(invalid, out _, out _), Is.False);
        }
        using var nonFinite = original.Duplicate();
        nonFinite[8] = double.NaN;
        Assert.That(StationDockingCodec.TryDecode(nonFinite, out _, out _), Is.False);
        using var missingStation = original.Duplicate();
        missingStation[3] = 0;
        Assert.That(StationDockingCodec.TryDecode(missingStation, out _, out _), Is.False);
        using var unknownPhase = original.Duplicate();
        unknownPhase[5] = 3;
        Assert.That(StationDockingCodec.TryDecode(unknownPhase, out _, out _), Is.False);
    }

    [Test]
    public void LateJoinBaselinePreservesAssignmentAndDeadlineAndIgnoresOlderUpdates()
    {
        var world = CreateWorld();
        try
        {
            var first = world.Players[1].ControlledShip!;
            var second = world.Players[2].ControlledShip!;
            var state = Assigned(world, first, 0);
            string? Resolve(int index) => index == 1 ? first.EntityId : index == 2 ? second.EntityId : null;
            var receiver = new StationDockingReceiver();
            using var baseline = new Array { StationDockingCodec.Encode(1, state), StationDockingCodec.Encode(2, second.Docking) };
            Assert.That(receiver.Apply(world, baseline, Resolve, true), Is.True);
            Assert.That(first.Docking, Is.EqualTo(state));
            using var old = new Array { StationDockingCodec.Encode(1, StationDockingState.Empty) };
            Assert.That(receiver.Apply(world, old, Resolve, false), Is.True);
            Assert.That(first.Docking.PermissionExpiresTick, Is.EqualTo(3050));
            using var conflicting = new Array { StationDockingCodec.Encode(1, state with { HubIndex = 1 }) };
            Assert.That(receiver.Apply(world, conflicting, Resolve, false), Is.False);
            Assert.That(first.Docking, Is.EqualTo(state));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void OnlyLiveDockingTransitionsTriggerSounds()
    {
        var world = CreateWorld();
        try
        {
            var first = world.Players[1].ControlledShip!;
            var second = world.Players[2].ControlledShip!;
            var changes = new List<bool>();
            world.ShipDockingChanged += ship => changes.Add(ship.Docking.IsDocked);
            var receiver = new StationDockingReceiver();
            string? Resolve(int index) => index == 1 ? first.EntityId : second.EntityId;
            var docked = Assigned(world, first, 0) with { Phase = StationDockingPhase.Docked };
            using var baseline = new Array { StationDockingCodec.Encode(1, docked), StationDockingCodec.Encode(2, second.Docking) };
            Assert.That(receiver.Apply(world, baseline, Resolve, true), Is.True);
            Assert.That(changes, Is.Empty);
            var released = StationDockingState.Empty with { Revision = 2, ReservationId = 1 };
            using var takeOff = new Array { StationDockingCodec.Encode(1, released) };
            using var landing = new Array { StationDockingCodec.Encode(1, docked with { Revision = 5, ReservationId = 2 }) };
            Assert.That(receiver.Apply(world, takeOff, Resolve, false, liftOffEntity: 2), Is.False);
            Assert.That(receiver.Apply(world, takeOff, Resolve, false, liftOffEntity: 1), Is.True);
            Assert.That(receiver.Apply(world, takeOff, Resolve, false, liftOffEntity: 1), Is.True);
            Assert.That(receiver.Apply(world, landing, Resolve, false, liftOffEntity: 1), Is.False);
            Assert.That(receiver.Apply(world, landing, Resolve, false), Is.True);
            Assert.That(receiver.Apply(world, landing, Resolve, false), Is.True);
            using var forcedRelease = new Array { StationDockingCodec.Encode(1, released with { Revision = 6, ReservationId = 2 }) };
            Assert.That(receiver.Apply(world, forcedRelease, Resolve, false), Is.True);
            Assert.That(first.Docking.IsDocked, Is.False);
            Assert.That(changes, Is.EqualTo(new[] { false, true }));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void HubChangesAreAtomicAndAllowReassignmentInOneBatch()
    {
        var world = CreateWorld();
        try
        {
            var first = world.Players[1].ControlledShip!;
            var second = world.Players[2].ControlledShip!;
            string? Resolve(int index) => index == 1 ? first.EntityId : index == 2 ? second.EntityId : null;
            var receiver = new StationDockingReceiver();
            using var invalid = new Array { StationDockingCodec.Encode(1, Assigned(world, first, 0)),
                StationDockingCodec.Encode(2, Assigned(world, second, 100)) };
            Assert.That(receiver.Apply(world, invalid, Resolve, false), Is.False);
            Assert.That(first.Docking, Is.EqualTo(StationDockingState.Empty));
            using var duplicate = new Array { StationDockingCodec.Encode(1, Assigned(world, first, 0)),
                StationDockingCodec.Encode(2, Assigned(world, second, 0)) };
            Assert.That(receiver.Apply(world, duplicate, Resolve, false), Is.False);
            Assert.That(first.Docking, Is.EqualTo(StationDockingState.Empty));
            Assert.That(second.Docking, Is.EqualTo(StationDockingState.Empty));

            var assigned = Assigned(world, first, 0);
            using var grant = new Array { StationDockingCodec.Encode(1, assigned) };
            Assert.That(receiver.Apply(world, grant, Resolve, false), Is.True);
            using var reassign = new Array { StationDockingCodec.Encode(2, Assigned(world, second, 0)),
                StationDockingCodec.Encode(1, StationDockingState.Empty with { Revision = 2, ReservationId = 1 }) };
            Assert.That(receiver.Apply(world, reassign, Resolve, false), Is.True);
            Assert.That(first.Docking.HasPermission, Is.False);
            Assert.That(second.Docking.HasPermission, Is.True);
        }
        finally { world.Clear(); world.Free(); }
    }

    private static StationDockingState Assigned(GameWorld world, ShipController ship, int hub) =>
        new(1, 1, world.SpaceStations[0].Id, hub, StationDockingPhase.Undocked, 3050, 0,
            Vector2.Zero, ship.ControllingPlayer!.ControlGeneration);

    private static GameWorld CreateWorld()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        TestSessionContext.InstallStations(world);
        for (var peer = 1; peer <= 2; peer++)
            world.Spawn(new ShipSpawnRecord(peer, Guid.NewGuid().ToString("N"), "fighter",
                world.SpaceStations[0].Position, 0, Vector2.Zero));
        return world;
    }
}
