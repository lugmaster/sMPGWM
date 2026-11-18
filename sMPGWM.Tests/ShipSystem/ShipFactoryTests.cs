using sMPGWM.Scripts.GameplayDataSystem;
using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.ShipSystem;

[Category("Godot")]
public class ShipFactoryTests
{
    [Test]
    public void EquipmentConfigurationCanRetryAfterPublicationFailure()
    {
        var ship = new ShipController { Definition = GameplayDefinitions.Current.Ships.GetById("fighter") };
        var store = new ItemStore();
        var notifications = 0;
        ship.Runtime.Changed += () =>
        {
            if (++notifications == 1) throw new InvalidOperationException("Reject first publication.");
        };
        try
        {
            Assert.Throws<InvalidOperationException>(() => ship.ConfigureEquipment(store, true));
            Assert.That(store.IsEmpty, Is.True);
            ship.ConfigureEquipment(store, true);
            Assert.That(notifications, Is.EqualTo(2));
            Assert.That(ship.Equipment.Items, Is.SameAs(store));
        }
        finally { ship.Free(); }
        Assert.That(store.IsEmpty, Is.True);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void HostAndReplicaKeepFixturePointsInShipLocalCoordinates(bool authoritative)
    {
        var data = GameplayDefinitions.Current.Ships.GetById("fighter");
        var store = new ItemStore();
        var ship = ShipFactory.Create(data, "fixture-points", new Vector2(100, 200), 1.5f, Vector2.One, store, authoritative, null);
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(ship);
        try
        {
            Assert.That(ship.Runtime.WeaponFixturePoints, Is.SameAs(data.WeaponFixturePoints));
            Assert.That(ship.Runtime.WeaponFixturePoints, Is.EqualTo(new[] { new Vector2(1, -15), new Vector2(1, 15) }));
        }
        finally { ship.Free(); }
        Assert.That(store.IsEmpty, Is.True);
    }

    [Test]
    public void LoadoutRequiresExplicitConfiguration()
    {
        var ship = new ShipController();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(ship);
        var store = new ItemStore();
        try
        {
            Assert.Throws<InvalidOperationException>(() => _ = ship.Runtime);
            Assert.Throws<InvalidOperationException>(() => _ = ship.Inventory);
            Assert.Throws<InvalidOperationException>(() => _ = ship.Equipment);
            ship.ConfigureEquipment(store, false);
            var equipment = ship.Equipment;
            Assert.That(equipment.Items, Is.SameAs(store));
            ship.ConfigureEquipment(store, false);
            Assert.That(ship.Equipment, Is.SameAs(equipment));
            Assert.Throws<InvalidOperationException>(() => ship.ConfigureEquipment(new ItemStore(), false));
        }
        finally { ship.Free(); }
        Assert.That(store.IsEmpty, Is.True);
    }

    [Test]
    public void FailureBeforeLoadoutPreservesCauseAndReleasesNode()
    {
        GamePlayProvider.CreateShip().Free();
        var data = GameplayDefinitions.Current.Ships.GetById("fighter");
        var store = new ItemStore();
        using var inventory = new InventoryController(store);
        InvalidOperationException? failure = null;
        inventory.Changed += _ => failure = Assert.Throws<InvalidOperationException>(() =>
            ShipFactory.Create(data, "failed-before-loadout", Vector2.Zero, 0, Vector2.Zero, store, false, null));
        var orphanCount = Performance.GetMonitor(Performance.Monitor.ObjectOrphanNodeCount);
        Assert.That(store.CreateItems(inventory.Container, "ion_thruster", 1), Is.EqualTo(InventoryResult.Success));
        Assert.That(failure, Is.Not.Null);
        Assert.That(failure!.InnerException, Is.TypeOf<InvalidOperationException>());
        Assert.That(failure.InnerException!.Message, Is.EqualTo("Cannot create storage during publication."));
        Assert.That(Performance.GetMonitor(Performance.Monitor.ObjectOrphanNodeCount), Is.EqualTo(orphanCount));
        inventory.Dispose();
        Assert.That(store.IsEmpty, Is.True);
    }

    [Test]
    public void FailureAfterLoadoutReleasesStoreAndAllowsRetry()
    {
        GamePlayProvider.CreateShip().Free();
        var data = GameplayDefinitions.Current.Ships.GetById("fighter");
        var invalid = new ShipDefinition("invalid-texture", data.Description, "res://scenes/game/game_objects/ship.tscn",
            Array.Empty<Vector2>(), new[] { Vector2.Zero }, data.StatModifiers, data.Mass, data.Health);
        var store = new ItemStore();
        var orphanCount = Performance.GetMonitor(Performance.Monitor.ObjectOrphanNodeCount);
        var failure = Assert.Throws<InvalidOperationException>(() => ShipFactory.Create(invalid, "failed-after-loadout", Vector2.Zero, 0, Vector2.Zero, store, false, null));
        Assert.That(failure!.InnerException, Is.TypeOf<InvalidCastException>());
        Assert.That(store.IsEmpty, Is.True);
        Assert.That(Performance.GetMonitor(Performance.Monitor.ObjectOrphanNodeCount), Is.EqualTo(orphanCount));
        var ship = ShipFactory.Create(data, "retry", Vector2.Zero, 0, Vector2.Zero, store, false, null);
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(ship);
        try { Assert.That(ship.Equipment.Items, Is.SameAs(store)); }
        finally { ship.Free(); }
        Assert.That(store.IsEmpty, Is.True);
    }
    [Test]
    public void ConstructionCompletesLoadoutAndOwnershipBeforeReturning()
    {
        var definition = GameplayDefinitions.Current.Ships.GetById("fighter");
        var store = new ItemStore();
        using var owner = new PlayerSession { ControllingPeerId = 1 };
        var ship = ShipFactory.Create(definition, "complete", Vector2.Zero, 0, Vector2.Zero, store, true, assembled =>
        {
            new StartLoadout().Equip(assembled, assembled.Inventory);
            assembled.Runtime.SetFaction(1);
            owner.AssignShip(assembled);
        });
        var replica = ShipFactory.Create(definition, "replica", Vector2.One, 0, Vector2.Zero, store, false);
        try
        {
            Assert.That(ship.Definition, Is.SameAs(definition));
            Assert.That(replica.Definition, Is.SameAs(definition));
            Assert.Throws<InvalidOperationException>(() => ship.Definition = definition);
            Assert.That(owner.ControlledShip, Is.SameAs(ship));
            Assert.That(ship.Inventory.Items, Is.SameAs(store));
            Assert.That(ship.Equipment.Items, Is.SameAs(store));
            Assert.That(ship.Runtime.CaptureState().Initialized, Is.True);
            Assert.That(ship.Runtime.Health.Current, Is.EqualTo(ship.Runtime.Health.Capacity));
            Assert.That(ship.Runtime.Shield.Current, Is.EqualTo(ship.Runtime.Shield.Capacity));
            Assert.That(ship.Weapons.Count, Is.GreaterThan(0));
            Assert.That(ship.MovementConfigurationRevision, Is.EqualTo(ship.Runtime.ConfigurationRevision));
        }
        finally { replica.Free(); ship.Free(); }
        Assert.That(owner.ControlledShip, Is.Null);
        Assert.That(store.IsEmpty, Is.True);
    }

    [Test]
    public void FailedInitializerReleasesItemsContainersAndOwnerBinding()
    {
        var definition = GameplayDefinitions.Current.Ships.GetById("fighter");
        var store = new ItemStore();
        using var owner = new PlayerSession { ControllingPeerId = 1 };
        var error = Assert.Throws<InvalidOperationException>(() =>
            ShipFactory.Create(definition, "rollback", Vector2.Zero, 0, Vector2.Zero, store, true, assembled =>
            {
                owner.AssignShip(assembled);
                new StartLoadout().Equip(assembled, assembled.Inventory);
                throw new ArgumentException("initializer failed");
            }));
        Assert.That(error!.InnerException, Is.TypeOf<ArgumentException>());
        Assert.That(owner.ControlledShip, Is.Null);
        Assert.That(store.IsEmpty, Is.True);
    }
}
