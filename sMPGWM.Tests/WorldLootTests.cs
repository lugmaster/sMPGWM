using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class WorldLootTests
{
    [TestCase(1)]
    [TestCase(2)]
    public void EitherPlayerCanCollectMinedOreAtTheBowWhileTheAsteroidIsSolid(int collector)
    {
        using var preparation = new SynchronousAsteroidPreparation();
        using var context = new TestWorldContext(new StartLoadout());
        var world = context.GameWorld;
        world.BindLocalPeer(1);
        var player = PlayerStartupData.Create();
        world.Spawn(new(1, "host", player.ShipId, Vector2.Zero, 0, Vector2.Zero));
        world.Spawn(new(2, "client", player.ShipId, new(0, 500), 0, Vector2.Zero));
        var ship = world.Players[collector].ControlledShip!;
        var forward = collector == 1 ? Vector2.Right : Vector2.Down;
        ship.Rotation = forward.Angle();

        var assets = AsteroidRuntimeTestData.Assets();
        var iron = AsteroidRuntimeTestData.IronAppearance(assets);
        var rock = new AsteroidInstanceRecord(1, 1, iron, ship.Position + forward * 250, 0);
        world.InstallAsteroids(assets, new AsteroidFieldLayout(1, 2,
            [new AsteroidFieldRecord(1, 0, rock.Position, 1) { Radius = 1500 }], [rock]));
        world._Process(0);
        Assert.That(world.IsAsteroidFieldReady(1), Is.True);

        var laser = (MiningLaserItemDefinition)GameplayDefinitions.Current.Items.GetById("mining_laser_mk1");
        var mining = world.GetAsteroidMiningState(rock.InstanceId);
        var releases = new List<Vector2>();
        var pickups = new List<(int, int)>();
        world.AsteroidDroppedLoot += releases.Add;
        world.LootCollected += (peer, stacks) => pickups.Add((peer, stacks));
        Assert.That(world.MineAsteroid(rock.InstanceId, laser, .5, rock.Position - forward, 0), Is.True);
        Assert.That(releases, Is.Empty);
        var duration = mining.Snapshot.InitialHardness * 0.35 / laser.Impact;
        Assert.That(world.MineAsteroid(rock.InstanceId, laser, duration, rock.Position - forward, 1), Is.True);
        Assert.That(mining.Snapshot.Active, Is.True);
        Assert.That(releases, Is.EqualTo(new[] { world.Loot.Drops[0].Position }));
        world.StepLoot(SimulationTiming.DeltaSeconds, _ => true);
        Assert.That(pickups, Is.Empty);
        Assert.That(world.Loot.Drops, Has.Count.EqualTo(1));
        var drop = world.Loot.Drops[0];
        var ore = world.ItemStore.GetItem(drop.ItemId);
        Assert.That(ore.DefinitionId, Is.EqualTo("iron_ore"));

        var bow = ShipPreparation.Get(ship.Definition.Presentation).ColliderBounds.End.X;
        ship.Position = drop.Position - forward * (bow + 20);
        world.StepLoot(SimulationTiming.DeltaSeconds, _ => true);
        Assert.That(world.Loot.Drops, Is.Empty);
        Assert.That(pickups, Is.EqualTo(new[] { (collector, 1) }));
        Assert.That(world.ItemStore.GetLocation(ore.Id).ContainerId, Is.EqualTo(ship.InventoryController.ItemContainer.Id));
        Assert.That(world.ItemStore.GetItem(ore.Id).Count, Is.EqualTo(ore.Count));
    }

    [Test]
    public void MiningAndPickupClipsVaryIndependentlyAndSeparateSimultaneousPickups()
    {
        using var preparation = new SynchronousAsteroidPreparation();
        using var context = new TestSessionContext();
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = world.LocalParticipant!.ControlledShip!;
        var listener = new AudioListener2D { GlobalPosition = ship.GlobalPosition };
        context.SceneWorld.AddChild(listener);
        listener.MakeCurrent();
        var effects = context.SceneWorld.GetNode<ShipSoundPresentation>("ShipSounds");
        AudioStreamPlayer2D Voice(int index) => effects.GetNode<AudioStreamPlayer2D>("SystemVoice" + index);
        var sounds = GameplayDefinitions.Current.SoundEffects;
        var laser = (MiningLaserItemDefinition)GameplayDefinitions.Current.Items.GetById("mining_laser_mk1");
        var assets = AsteroidRuntimeTestData.Assets();
        var rock = new AsteroidInstanceRecord(1, 1, AsteroidRuntimeTestData.IronAppearance(assets),
            ship.GlobalPosition + Vector2.Up * 230, 0);
        world.ClearAsteroids();
        world.InstallAsteroids(assets, new AsteroidFieldLayout(1, 2,
            [new AsteroidFieldRecord(1, 0, rock.Position, 1) { Radius = 1500 }], [rock]));
        world._Process(0);
        var duration = world.GetAsteroidMiningState(1).Snapshot.InitialHardness / laser.Impact;
        Assert.That(world.MineAsteroid(1, laser, duration * .05, rock.Position, 1), Is.True);
        Assert.That(Voice(0).Stream, Is.Null);
        world.PickupRadius = 500;
        for (var i = 0; i < 3; i++)
        {
            Assert.That(world.MineAsteroid(1, laser, duration * .2, rock.Position, i + 2), Is.True);
            Assert.That(world.Loot.Drops, Has.Count.EqualTo(1));
            var impact = Voice(i * 2);
            Assert.That(impact.GlobalPosition, Is.EqualTo(world.Loot.Drops[0].Position));
            Assert.That(impact.Bus.ToString(), Is.EqualTo("Impacts"));
            Assert.That(impact.VolumeDb, Is.EqualTo(-16f));
            Assert.That(sounds.MiningBreakLoose.SoundPaths, Does.Contain(impact.Stream.ResourcePath));
            world.StepLoot(0, _ => true);
            Assert.That(world.Loot.Drops, Is.Empty);
            var pickup = Voice(i * 2 + 1);
            Assert.That(pickup.Bus.ToString(), Is.EqualTo("Abilities"));
            Assert.That(pickup.VolumeDb, Is.EqualTo(-7f));
            Assert.That(pickup.GlobalPosition, Is.EqualTo(listener.GlobalPosition));
            Assert.That(sounds.ItemPickup.SoundPaths, Does.Contain(pickup.Stream.ResourcePath));
            if (i > 0)
            {
                Assert.That(impact.Stream, Is.Not.SameAs(Voice(i * 2 - 2).Stream));
                Assert.That(pickup.Stream, Is.Not.SameAs(Voice(i * 2 - 1).Stream));
            }
            effects._Process(.1);
        }

        Assert.That(world.Loot.Spawn("iron_ore", 51, ship.GlobalPosition, Vector2.Zero), Is.True);
        Assert.That(Voice(6).Stream, Is.Null);
        var cargo = ship.InventoryController.ItemContainer;
        var prepare = cargo.PrepareChange;
        cargo.PrepareChange = _ => throw new InvalidOperationException("Reject pickup");
        world.StepLoot(0, _ => true);
        Assert.That(world.Loot.Drops, Has.Count.EqualTo(3));
        Assert.That(Voice(6).Stream, Is.Null);
        cargo.PrepareChange = prepare;
        world.StepLoot(0, _ => true);
        Assert.That(sounds.ItemPickup.SoundPaths, Does.Contain(Voice(6).Stream.ResourcePath));
        Assert.That(Voice(7).Stream, Is.Null);
        effects._Process(.1);
        Assert.That(sounds.ItemPickup.SoundPaths, Does.Contain(Voice(7).Stream.ResourcePath));
        Assert.That(Voice(7).Stream, Is.Not.SameAs(Voice(6).Stream));
        context.GameSession.NetworkManager.ClearShotPresentation(Guid.NewGuid(), 5);
        effects._Process(.1);
        Assert.That(Voice(0).Stream, Is.Null);
        Assert.That(Voice(7).Stream, Is.Null);
    }

    [Test]
    public void PickupIncludesTheHullInteriorAndExcludesDistantCornersOfTheSearchBounds()
    {
        using var context = new TestWorldContext(new StartLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = world.Players[1].ControlledShip!;
        var bounds = ShipPreparation.Get(ship.Definition.Presentation).ColliderBounds;
        var outside = ship.ToGlobal(bounds.End + Vector2.One * (world.PickupRadius * 0.8f));
        Assert.That(world.Loot.Spawn("iron_ore", 1, ship.GlobalPosition, Vector2.Zero), Is.True);
        Assert.That(world.Loot.Spawn("iron_ore", 1, outside, Vector2.Zero), Is.True);

        world.StepLoot(SimulationTiming.DeltaSeconds, _ => true);

        Assert.That(world.Loot.Drops, Has.Count.EqualTo(1));
        Assert.That(world.Loot.Drops[0].Position, Is.EqualTo(outside));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PublicationFailureKeepsDropConsistentWithCommittedInventory(bool partial)
    {
        var store = new ItemStore();
        using var loot = new WorldLootStore(store);
        var inventory = store.CreateContainer(1);
        if (partial) store.CreateItems(inventory, "iron_ore", 23);
        loot.Spawn("iron_ore", 10, Vector2.Zero, Vector2.Zero);
        var drop = loot.Drops[0];
        var revision = loot.Revision;
        inventory.Changed += () => throw new InvalidOperationException("Subscriber failed after commit");
        Assert.Throws<InvalidOperationException>(() => loot.Collect(drop.Id, inventory));
        Assert.That(loot.Revision, Is.GreaterThan(revision));
        Assert.That(store.GetItem(inventory.Slots[0]!.Value).Count, Is.EqualTo(partial ? 25 : 10));
        if (partial)
        {
            Assert.That(loot.Drops.Count, Is.EqualTo(1));
            Assert.That(store.GetItem(drop.ItemId).Count, Is.EqualTo(8));
            Assert.That(drop.Revision, Is.EqualTo(2));
        }
        else
        {
            Assert.That(loot.Drops, Is.Empty);
            Assert.That(loot.Collect(drop.Id, inventory), Is.Zero);
        }
    }

    [Test]
    public void ReplicaContainerCollisionUsesLocalStorageAndRetainsRemoteIdentityAcrossDeltas()
    {
        var hostStore = new ItemStore();
        using var host = new WorldLootStore(hostStore);
        Assert.That(host.Spawn("iron_ore", 10, Vector2.Zero, Vector2.Right), Is.True);
        var clientStore = new ItemStore();
        using var client = new WorldLootStore(clientStore);
        var inventory = clientStore.CreateContainer(1);
        Assert.That(clientStore.CreateItems(inventory, "graphite_regolith", 5), Is.EqualTo(InventoryResult.Success));
        var inventoryItem = inventory.Slots[0]!.Value;
        var authoritative = host.Capture()[0];
        authoritative = authoritative with { Items = new ItemContainerState(inventory.Id, authoritative.Items.Revision, 0, authoritative.Items.Slots) };
        Assert.That(client.ApplySnapshot([authoritative]), Is.True);
        var local = client.Drops[0].Container;
        Assert.That(local.Id, Is.Not.EqualTo(inventory.Id));
        Assert.That(client.Capture()[0].Items.Id, Is.EqualTo(inventory.Id));
        Assert.That(clientStore.GetItem(inventoryItem).Count, Is.EqualTo(5));
        var moved = authoritative with { Position = Vector2.Right * 3, Revision = authoritative.Revision + 1 };
        Assert.That(client.ApplyChanges([], [], [new(moved.Id, moved.Revision, moved.Items.Revision, moved.Position, moved.Drift)]), Is.True);
        Assert.That(client.Drops[0].Container, Is.SameAs(local));
        Assert.That(client.Drops[0].Position, Is.EqualTo(moved.Position));
        var smallerItem = new ItemEntity(authoritative.Items.Slots[0]!.Id, authoritative.Items.Slots[0]!.ItemDefinition, 4);
        var partial = moved with { Revision = moved.Revision + 1,
            Items = new ItemContainerState(inventory.Id, moved.Items.Revision + 1, 0, [smallerItem]) };
        Assert.That(client.ApplyChanges([partial], [], []), Is.True);
        Assert.That(clientStore.GetItem(client.Drops[0].ItemId).Count, Is.EqualTo(4));
        Assert.That(client.Capture()[0].Items.Id, Is.EqualTo(inventory.Id));
        Assert.That(client.ApplyChanges([], [authoritative.Id], []), Is.True);
        Assert.That(client.Drops, Is.Empty);
        Assert.That(clientStore.GetItem(inventoryItem).Count, Is.EqualTo(5));
    }

    [Test]
    public void DropsUseDistinctStacksRespectLimitsAndConservePartialPickups()
    {
        var store = new ItemStore();
        using var loot = new WorldLootStore(store);
        var inventory = store.CreateContainer(1);
        Assert.That(store.CreateItems(inventory, "iron_ore", 23), Is.EqualTo(InventoryResult.Success));
        Assert.That(loot.Spawn("iron_ore", 65, Vector2.Zero, Vector2.Right), Is.True);
        Assert.That(loot.Drops.Count, Is.EqualTo(3));
        var identities = new HashSet<ItemEntityId>();
        foreach (var drop in loot.Drops) Assert.That(identities.Add(drop.ItemId), Is.True);
        var id = loot.Drops[0].Id;
        Assert.That(loot.Collect(id, inventory), Is.EqualTo(2));
        Assert.That(store.GetItem(loot.Drops[0].ItemId).Count, Is.EqualTo(23));
        Assert.That(loot.Collect(id, inventory), Is.Zero);
        var second = store.CreateContainer(1);
        Assert.That(loot.Collect(id, second), Is.EqualTo(23));
        Assert.That(loot.Collect(id, inventory), Is.Zero);
        var total = store.GetItem(inventory.Slots[0]!.Value).Count + store.GetItem(second.Slots[0]!.Value).Count;
        foreach (var drop in loot.Drops) total += store.GetItem(drop.ItemId).Count;
        Assert.That(total, Is.EqualTo(88));
    }

    [Test]
    public void FailedTransactionPreservesOreAndDropRevision()
    {
        var store = new ItemStore();
        using var loot = new WorldLootStore(store);
        loot.Spawn("iron_ore", 10, Vector2.Zero, Vector2.Zero);
        var inventory = store.CreateContainer(1);
        inventory.PrepareChange = _ => throw new InvalidOperationException("Reject");
        var revision = loot.Revision;
        Assert.That(loot.Collect(loot.Drops[0].Id, inventory), Is.Zero);
        Assert.That(store.GetItem(loot.Drops[0].ItemId).Count, Is.EqualTo(10));
        Assert.That(loot.Revision, Is.EqualTo(revision));
        Assert.That(inventory.Slots[0], Is.Null);
    }

    [Test]
    public void GrowingInventoryAndCompetingCollectorsNeverDuplicate()
    {
        var store = new ItemStore();
        using var loot = new WorldLootStore(store);
        loot.Spawn("iron_ore", 25, Vector2.Zero, Vector2.Zero);
        var a = store.CreateContainer(0, 1);
        var b = store.CreateContainer(1);
        var id = loot.Drops[0].Id;
        Assert.That(loot.Collect(id, a), Is.EqualTo(25));
        Assert.That(loot.Collect(id, b), Is.Zero);
        Assert.That(loot.Drops, Is.Empty);
        Assert.That(store.GetItem(a.Slots[0]!.Value).Count, Is.EqualTo(25));
    }

    [Test]
    public void RestoreRetainsIdentityPositionDriftAndInventoryOwnership()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        var restored = new GameWorld { AuthoritativeItems = true };
        try
        {
            Assert.That(world.SpawnResourceLoot("iron_ore", 65, new(100, 20), Vector2.Up), Is.True);
            world.Loot.Advance(0.5);
            var rows = world.Loot.Capture();
            restored.RestoreState(world.CaptureState(30, 0));
            Assert.That(restored.Loot.Drops.Count, Is.EqualTo(rows.Length));
            var capturedAgain = restored.Loot.Capture();
            for (var i = 0; i < rows.Length; i++) Assert.That(capturedAgain[i].Items.Id, Is.EqualTo(rows[i].Items.Id));
            for (var i = 0; i < rows.Length; i++)
            {
                var drop = restored.Loot.Drops[i];
                Assert.That(drop.Id, Is.EqualTo(rows[i].Id));
                Assert.That(drop.Position, Is.EqualTo(rows[i].Position));
                Assert.That(drop.Drift, Is.EqualTo(rows[i].Drift));
                Assert.That(restored.ItemStore.GetLocation(drop.ItemId).ContainerId, Is.EqualTo(drop.Container.Id));
            }
        }
        finally { world.Clear(); world.Free(); restored.Clear(); restored.Free(); }
    }

    [Test]
    public void InvalidReplicaOwnershipDoesNotDiscardExistingLoot()
    {
        var store = new ItemStore();
        using var loot = new WorldLootStore(store);
        loot.Spawn("iron_ore", 10, Vector2.Zero, Vector2.Zero);
        var original = loot.Capture();
        var player = store.CreateContainer(1);
        store.CreateItems(player, "iron_ore", 10);
        var bad = original[0] with { Items = new ItemContainerState(original[0].Items.Id, 2, 0,
            new[] { store.GetItem(player.Slots[0]!.Value) }) };
        Assert.That(loot.ApplySnapshot(new[] { bad }), Is.False);
        Assert.That(loot.Drops[0].ItemId, Is.EqualTo(original[0].Items.Slots[0]!.Id));
        Assert.That(store.GetItem(loot.Drops[0].ItemId).Count, Is.EqualTo(10));
    }
}
