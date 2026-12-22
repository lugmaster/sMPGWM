using Godot;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;
using GameWorld = sMPGWM.Scripts.WorldSystem.GameWorld;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public class WorldTopologyTests
{
    private static ShipSpawnRecord Record(int peer) => new(peer, Guid.NewGuid().ToString("N"), "fighter",
        new Vector2(peer * 300, 100), 0, Vector2.Zero);

    [Test]
    public void TopologyRevisionTracksBindingsAndEntityLifetimeWithoutTrackingMovement()
    {
        var world = new GameWorld();
        try
        {
            var revision = world.TopologyRevision;
            world.Spawn(Record(1));
            Assert.That(world.TopologyRevision, Is.GreaterThan(revision));
            var ship = world.Players[1].ControlledShip!;
            revision = world.TopologyRevision;
            ship.Position += new Vector2(100, 200);
            Assert.That(world.TopologyRevision, Is.EqualTo(revision));
            Assert.That(world.CaptureTopology().Entities[0].Position, Is.EqualTo(ship.GlobalPosition));
            world.Players[1].AssignShip(null);
            Assert.That(world.TopologyRevision, Is.GreaterThan(revision));
            revision = world.TopologyRevision;
            world.Players[1].AssignShip(ship);
            Assert.That(world.TopologyRevision, Is.GreaterThan(revision));
            revision = world.TopologyRevision;
            world.Players[1].ApplyGeneration(world.Players[1].ControlGeneration + 1);
            Assert.That(world.TopologyRevision, Is.GreaterThan(revision));
            revision = world.TopologyRevision;
            world.Players[1].ApplyGeneration(world.Players[1].ControlGeneration);
            Assert.That(world.TopologyRevision, Is.EqualTo(revision));
            world.Players[1].CompleteRespawn();
            Assert.That(world.TopologyRevision, Is.GreaterThan(revision));
            var uncontrolled = world.SpawnEntity(EntitySpawnRecord.From(Record(2)));
            revision = world.TopologyRevision;
            uncontrolled.Free();
            Assert.That(world.TopologyRevision, Is.GreaterThan(revision));
            Assert.That(world.Entities.ContainsKey(uncontrolled.EntityId), Is.False);
            revision = world.TopologyRevision;
            world.Despawn(1);
            Assert.That(world.TopologyRevision, Is.GreaterThan(revision));
            Assert.That(world.Entities, Is.Empty);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void DetachedShipRemainsOwnedByWorldUntilCleanup()
    {
        var world = new GameWorld();
        try
        {
            var record = Record(1);
            var ship = world.SpawnEntity(EntitySpawnRecord.From(record));
            Assert.That(world.Players, Is.Empty);
            Assert.That(ship.GetParent(), Is.SameAs(world));
            Assert.Throws<InvalidOperationException>(() => world.SpawnEntity(EntitySpawnRecord.From(record)));
            var player = new PlayerSession { ControllingPeerId = 1 };
            player.AssignShip(ship);
            player.AssignShip(null);
            Assert.That(ship.GetParent(), Is.SameAs(world));
            Assert.That(ship.IsQueuedForDeletion(), Is.False);
            Assert.That(world.CaptureTopology().Entities, Is.EqualTo(new[] { EntitySpawnRecord.From(record) }));
            world.Clear();
            Assert.That(ship.IsQueuedForDeletion(), Is.True);
        }
        finally { world.Free(); }
    }

    [Test]
    public void LateJoinKeepsShiplessHostAndUncontrolledEntities()
    {
        var source = new GameWorld(); var joined = new GameWorld();
        try
        {
            var first = Record(1); source.Spawn(first); source.Spawn(Record(2));
            source.Players[1].AssignShip(null);
            var topology = source.CaptureTopology();
            var registry = new SessionEntityRegistry();
            using var payload = WorldTopologyCodec.Encode(topology, registry.GetOrAdd);
            Assert.That(WorldTopologyCodec.TryRead(payload, registry.Resolve, out var parsed), Is.True);
            joined.ApplyTopology(parsed);
            Assert.That(joined.Players.Keys, Is.EquivalentTo(new[] { 1, 2 }));
            Assert.That(joined.Players[1].ControlledShip, Is.Null);
            Assert.That(joined.Players[1].ControlGeneration, Is.EqualTo(2));
            Assert.That(joined.Entities.ContainsKey(first.EntityId), Is.True);
            var restored = joined.CaptureTopology();
            Assert.That(restored.Participants, Is.EquivalentTo(topology.Participants));
            Assert.That(restored.Entities, Is.EquivalentTo(topology.Entities));
        }
        finally { source.Free(); joined.Free(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ParticipantDepartureKeepsOnlyEntitiesPresentInTopology(bool retainEntity)
    {
        var world = new GameWorld();
        try
        {
            var first = Record(1);
            var second = Record(2);
            world.Spawn(first);
            world.Spawn(second);
            var departing = world.Players[1];
            var body = departing.ControlledShip!;
            var remaining = world.Players[2].ControlledShip!;
            var entities = retainEntity
                ? new[] { EntitySpawnRecord.From(first), EntitySpawnRecord.From(second) }
                : new[] { EntitySpawnRecord.From(second) };
            var topology = new WorldTopology(new[] { new ParticipantBinding(2, 1, second.EntityId) }, entities);

            Assert.That(world.ApplyTopology(topology), Is.EqualTo(new[] { 1 }));
            Assert.That(world.Players.ContainsKey(1), Is.False);
            Assert.That(departing.ControlledShip, Is.Null);
            Assert.That(world.Players[2].ControlledShip, Is.SameAs(remaining));
            Assert.That(world.Entities.ContainsKey(first.EntityId), Is.EqualTo(retainEntity));
            Assert.That(body.IsQueuedForDeletion(), Is.EqualTo(!retainEntity));
            Assert.That(world.ApplyTopology(topology), Is.Empty);
        }
        finally { world.Free(); }
    }

    [Test]
    public void RespawnAtEntityCapacityReplacesTheShipInOneControlChange()
    {
        using var client = new TestWorldContext(authoritative: false);
        var world = client.GameWorld;
        world.Spawn(Record(1));
        var owner = world.Players[1];
        var previous = owner.ControlledShip!;
        var entities = new EntitySpawnRecord[WorldTopology.MaxEntities];
        for (var i = 1; i < entities.Length; i++)
        {
            entities[i] = EntitySpawnRecord.From(Record(i + 1));
            world.SpawnEntity(entities[i]);
        }

        entities[0] = EntitySpawnRecord.From(Record(1));
        var generation = owner.ControlGeneration + 1;
        var topology = new WorldTopology([new(1, generation, entities[0].EntityId)], entities);
        var changes = 0;
        owner.ControlledShipChanged += (_, _) => changes++;

        Assert.That(world.ApplyTopology(topology), Is.EqualTo(new[] { 1 }));
        Assert.That(world.Entities, Has.Count.EqualTo(WorldTopology.MaxEntities));
        Assert.That(world.Entities.ContainsKey(previous.EntityId), Is.False);
        Assert.That(previous.IsQueuedForDeletion(), Is.True);
        Assert.That(owner.ControlledShip, Is.SameAs(world.Entities[entities[0].EntityId]));
        Assert.That(owner.ControlGeneration, Is.EqualTo(generation));
        Assert.That(changes, Is.EqualTo(1));
    }

    [Test]
    public void DetachmentPreservesBodyAndRejectsStaleTopology()
    {
        var world = new GameWorld();
        try
        {
            var first = Record(1); var second = Record(2);
            world.Spawn(first); world.Spawn(second);
            var initial = world.CaptureTopology();
            var a = world.Entities[first.EntityId]; var b = world.Entities[second.EntityId];
            var detached = new WorldTopology(new[] { new ParticipantBinding(1, 2, ""),
                new ParticipantBinding(2, 1, second.EntityId) }, initial.Entities);
            Assert.That(world.ApplyTopology(detached), Is.EqualTo(new[] { 1 }));
            Assert.That(world.Players[1].ControlledShip, Is.Null);
            Assert.That(world.Players[2].ControlledShip, Is.SameAs(b));
            Assert.That(world.Entities[first.EntityId], Is.SameAs(a));
            Assert.That(a.IsQueuedForDeletion(), Is.False);
            Assert.That(world.ApplyTopology(detached), Is.Empty);
            Assert.Throws<InvalidOperationException>(() => world.ApplyTopology(initial));
            Assert.That(world.Players[1].ControlledShip, Is.Null);
            Assert.That(world.Players[2].ControlledShip, Is.SameAs(b));
        }
        finally { world.Free(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void EveryRemoteProxyIsRestoredBeforeLocalReplay(bool reverse)
    {
        var world = new GameWorld();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        try
        {
            for (var peer = 1; peer <= 3; peer++) world.Spawn(Record(peer));
            var owner = world.Players[1]; owner.ControlledShip!.SetLocalControl(true);
            var prediction = new LocalMovementPrediction();
            var baseline = MovementStateAdapter.Capture(1, owner, 0);
            prediction.ApplyBaseline(0, baseline, owner.ControlledShip);
            for (var i = 0; i < 4; i++) prediction.Step(1, owner);
            var samples = new MovementSample[world.Players.Count];
            var index = 0;
            foreach (var (peer, player) in world.Players)
                samples[index++] = MovementStateAdapter.Capture(peer, player, 0) with
                    { Position = player.ControlledShip!.GlobalPosition + new Vector2(10, 0), FlightState = FlightState.Floating };
            if (reverse) Array.Reverse(samples);
            var presentation = new RemoteMovementPresentation();
            var replays = 0;
            MovementSnapshotApplication.Apply(samples, world.Players,
                (remote, sample) => presentation.Apply(sample.Peer, remote.ControlledShip!, 2, sample, false),
                (local, sample) =>
                {
                    foreach (var proxy in samples)
                        if (proxy.Peer != 1)
                            Assert.That(world.Players[proxy.Peer].ControlledShip!.GlobalPosition, Is.EqualTo(proxy.Position));
                    Assert.That(prediction.Reconcile(1, local, 2, sample), Is.True);
                    replays++;
                });
            Assert.That(replays, Is.EqualTo(1));
            Assert.That(owner.ControlledShip.GlobalPosition.X, Is.EqualTo(baseline.Position.X + 10).Within(.01));
            Assert.That(world.Players[2].ControlledShip!.FlightState, Is.EqualTo(FlightState.Floating));
        }
        finally { world.Free(); }
    }
}
