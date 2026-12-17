using System.Reflection;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class ItemPublicationTests
{
    [Test]
    public void UnchangedTenPlayerPublicationDoesNotAllocate()
    {
        var world = new GameWorld();
        var network = new NetworkManager { GameWorld = world };
        try
        {
            var joins = new HostJoinProtocol(10000);
            typeof(NetworkManager).GetField("_joins", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(network, joins);
            var published = Field<Dictionary<int, (long, long, long)>>(network, "_publishedItemRevisions");
            var groups = Field<Dictionary<(int Recipient, int Owner), (long, long)>>(network, "_groupPublished");
            for (var peer = 1; peer <= 10; peer++)
            {
                world.ApproveSpawn(peer, PlayerStartupData.Create());
                if (peer == 1) continue;
                joins.Begin(peer, 0);
                joins.Advance(peer, PeerJoinPhase.Connected, PeerJoinPhase.Verified, 0);
                joins.Advance(peer, PeerJoinPhase.Verified, PeerJoinPhase.Spawning, 0);
                joins.Advance(peer, PeerJoinPhase.Spawning, PeerJoinPhase.Ready, 0);
            }
            foreach (var player in world.Participants)
            {
                published[player.ControllingPeerId] = (player.ControlGeneration, player.ControlledShip!.InventoryController.Revision, player.ControlledShip!.EquipmentController.Revision);
                for (var recipient = 2; recipient <= 10; recipient++)
                    groups[(recipient, player.ControllingPeerId)] = (player.ControlGeneration, player.ControlledShip.EquipmentController.Revision);
            }
            var publish = typeof(NetworkManager).GetMethod("PublishItemChanges", BindingFlags.Instance | BindingFlags.NonPublic)!
                .CreateDelegate<Action>(network);
            for (var i = 0; i < 100; i++) publish();
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++) publish();
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.Zero);
        }
        finally { network.Free(); world.Clear(); world.Free(); }
    }

    [Test]
    public void MovementRecoveryOnlyRequiresItemsWhenTheirReliableVersionChanges()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        var network = new NetworkManager { GameWorld = world };
        try
        {
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var owner = world.Players[2];
            var ship = owner.ControlledShip!;
            var needsPublication = typeof(NetworkManager).GetMethod("ItemsNeedPublication", BindingFlags.Instance | BindingFlags.NonPublic)!
                .CreateDelegate<Func<PlayerSession, bool>>(network);
            var published = Field<Dictionary<int, (long, long, long)>>(network, "_publishedItemRevisions");
            Assert.That(needsPublication(owner), Is.True, "A joining peer needs its initial baseline.");
            published[2] = (owner.ControlGeneration, ship.InventoryController.Revision, ship.EquipmentController.Revision);
            Assert.That(needsPublication(owner), Is.False, "Movement recovery must not resend unchanged reliable items.");
            Assert.That(ship.InventoryController.ItemStore.CreateItems(ship.InventoryController.ItemContainer, "ion_thruster", 1),
                Is.EqualTo(InventoryResult.Success));
            Assert.That(needsPublication(owner), Is.True);
            published[2] = (owner.ControlGeneration, ship.InventoryController.Revision, ship.EquipmentController.Revision);
            Assert.That(needsPublication(owner), Is.False);
            var item = ship.InventoryController.InventorySnapshot.Occupied[0];
            var slot = ship.EquipmentController.FindSlot("engine");
            Assert.That(ship.InventoryController.ItemStore.TransferItem(item.Entity.Id,
                new ItemLocation(ship.InventoryController.ItemContainer.Id, item.Address),
                new ItemLocation(ship.EquipmentController.ItemContainer.Id, slot), ship.InventoryController.Revision,
                ship.EquipmentController.Revision), Is.EqualTo(TransferResult.Success));
            Assert.That(needsPublication(owner), Is.True, "Equipment changes must precede recovery movement.");
            published[2] = (owner.ControlGeneration, ship.InventoryController.Revision, ship.EquipmentController.Revision);
            owner.AssignShip(null);
            owner.AssignShip(ship);
            Assert.That(needsPublication(owner), Is.True, "A replaced binding needs a fresh baseline.");
        }
        finally { network.Free(); world.Clear(); world.Free(); }
    }

    [Test]
    public void DepartureKeepsUnaffectedEquipmentVersionsAndRequestOutcomes()
    {
        var network = new NetworkManager();
        try
        {
            var groups = Field<Dictionary<(int Recipient, int Owner), (long, long)>>(network, "_groupPublished");
            groups[(2, 3)] = (4, 5);
            groups[(3, 2)] = (6, 7);
            groups[(3, 1)] = (8, 9);
            var outcomes = Field<Dictionary<int, (long, TransferResult)>>(network, "_groupOutcomes");
            outcomes[2] = (10, TransferResult.Success);
            outcomes[3] = (11, TransferResult.NoChange);
            var remove = typeof(NetworkManager).GetMethod("RemovePlayerItems", BindingFlags.Instance | BindingFlags.NonPublic)!
                .CreateDelegate<Action<int>>(network);
            remove(2);
            Assert.That(groups.Count, Is.EqualTo(1));
            Assert.That(groups[(3, 1)], Is.EqualTo((8L, 9L)));
            Assert.That(outcomes.Count, Is.EqualTo(1));
            Assert.That(outcomes[3], Is.EqualTo((11L, TransferResult.NoChange)));
        }
        finally { network.Free(); }
    }

    [TestCase(5)]
    [TestCase(10)]
    public void EncodingOncePerOwnerAvoidsRecipientScaledSnapshotAllocation(int players)
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new DevelopmentLoadout() };
        try
        {
            world.ApproveSpawn(1, PlayerStartupData.Create());
            var snapshot = world.Players[1].ControlledShip!.EquipmentController.EquipmentSnapshot;
            for (var i = 0; i < 100; i++) Encode();
            var repeated = Measure(players - 1);
            var shared = Measure(1);
            TestContext.Out.WriteLine($"Equipment codec bytes/100 owner updates, {players} players: per-recipient control={repeated}; once per owner={shared}. Excludes RPC marshalling and native allocations.");
            Assert.That(shared, Is.GreaterThan(0));
            Assert.That(repeated, Is.GreaterThan(shared * (players - 2)));

            long Measure(int recipients)
            {
                // Temporary Godot Variants have finalizers registered in a global tracker.
                // Drain the previous sample before measuring another sample's allocations.
                GC.Collect();
                GC.WaitForPendingFinalizers();
                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 100; i++)
                    for (var recipient = 0; recipient < recipients; recipient++) Encode();
                return GC.GetAllocatedBytesForCurrentThread() - before;
            }

            void Encode()
            {
                using var slots = ItemSnapshotCodec.EncodeSlots(snapshot.Slots);
                using var groups = WeaponGroupSnapshotCodec.Encode(snapshot.WeaponGroupConfiguration, snapshot.EquippedConsumables);
            }
        }
        finally { world.Clear(); world.Free(); }
    }

    private static T Field<T>(NetworkManager network, string name) =>
        (T)typeof(NetworkManager).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(network)!;
}
