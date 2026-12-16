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
    [TestCase("fighter")]
    [TestCase("fighter_m")]
    public void PreparedVisualsAreSharedWhileNodeCollisionChangesStayLocal(string name)
    {
        var definition = GameplayDefinitions.Current.Ships.GetById(name);
        var variant = new ShipDefinition("variant", "", definition.Presentation, new(), 1, 100);
        ShipPreparation.Prepare(GameplayDefinitions.Current.ShipPresentations.All);
        var first = ShipFactory.Create(definition, "first-prepared", Vector2.Zero, 0, Vector2.Zero);
        var second = ShipFactory.Create(variant, "second-prepared", Vector2.Zero, 0, Vector2.Zero);
        try
        {
            var firstTexture = first.GetNode<Sprite2D>("ShipVisuals/Sprite2D").Texture;
            Assert.That(second.GetNode<Sprite2D>("ShipVisuals/Sprite2D").Texture, Is.SameAs(firstTexture));
            var polygon = first.GetNode<CollisionPolygon2D>("CollisionPolygon2D").Polygon;
            Assert.That(polygon.Length, Is.GreaterThanOrEqualTo(3));
            if (definition.Presentation.ColliderType == "provided")
                Assert.That(polygon, Is.EqualTo(definition.Presentation.ColliderPoints));
            first.GetNode<CollisionPolygon2D>("CollisionPolygon2D").Polygon = [Vector2.Zero, Vector2.One, Vector2.Left];
            Assert.That(second.GetNode<CollisionPolygon2D>("CollisionPolygon2D").Polygon, Is.EqualTo(polygon));
        }
        finally { first.Free(); second.Free(); }
    }

    [Test]
    public void EquipmentConfigurationCanRetryAfterPublicationFailure()
    {
        var ship = new ShipController { Definition = GameplayDefinitions.Current.Ships.GetById("fighter") };
        var store = new ItemStore();
        var notifications = 0;
        ship.ShipRuntime.Changed += () =>
        {
            if (++notifications == 1) throw new InvalidOperationException("Reject first publication.");
        };
        try
        {
            Assert.Throws<InvalidOperationException>(() => ship.ConfigureEquipment(store, true));
            Assert.That(store.IsEmpty, Is.True);
            ship.ConfigureEquipment(store, true);
            Assert.That(notifications, Is.EqualTo(2));
            Assert.That(ship.EquipmentController.ItemStore, Is.SameAs(store));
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
            Assert.That(ship.ShipRuntime.WeaponFixturePoints, Is.SameAs(data.Presentation.WeaponFixturePoints));
            Assert.That(ship.ShipRuntime.WeaponFixturePoints, Is.EqualTo(new[] { new Vector2(1, -15), new Vector2(1, 15) }));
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
            Assert.Throws<InvalidOperationException>(() => _ = ship.ShipRuntime);
            Assert.Throws<InvalidOperationException>(() => _ = ship.InventoryController);
            Assert.Throws<InvalidOperationException>(() => _ = ship.EquipmentController);
            ship.ConfigureEquipment(store, false);
            var equipment = ship.EquipmentController;
            Assert.That(equipment.ItemStore, Is.SameAs(store));
            ship.ConfigureEquipment(store, false);
            Assert.That(ship.EquipmentController, Is.SameAs(equipment));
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
        Assert.That(store.CreateItems(inventory.ItemContainer, "ion_thruster", 1), Is.EqualTo(InventoryResult.Success));
        Assert.That(failure, Is.Not.Null);
        Assert.That(failure!.InnerException, Is.TypeOf<InvalidOperationException>());
        Assert.That(failure.InnerException!.Message, Is.EqualTo("Cannot create storage during publication."));
        Assert.That(Performance.GetMonitor(Performance.Monitor.ObjectOrphanNodeCount), Is.EqualTo(orphanCount));
        inventory.Dispose();
        Assert.That(store.IsEmpty, Is.True);
    }

    [Test]
    public void UnpreparedPresentationIsRejectedWithoutChangingStore()
    {
        GamePlayProvider.CreateShip().Free();
        var data = GameplayDefinitions.Current.Ships.GetById("fighter");
        var invalid = new ShipDefinition("unprepared", data.Description, data.Presentation with { },
            data.StatModifiers, data.Mass, data.Health);
        var store = new ItemStore();
        var orphanCount = Performance.GetMonitor(Performance.Monitor.ObjectOrphanNodeCount);
        var failure = Assert.Throws<InvalidOperationException>(() => ShipFactory.Create(invalid, "failed-after-loadout", Vector2.Zero, 0, Vector2.Zero, store, false, null));
        Assert.That(failure!.InnerException, Is.TypeOf<InvalidOperationException>());
        Assert.That(failure.InnerException!.Message, Does.Contain("have not been prepared"));
        Assert.That(store.IsEmpty, Is.True);
        Assert.That(Performance.GetMonitor(Performance.Monitor.ObjectOrphanNodeCount), Is.EqualTo(orphanCount));
        var ship = ShipFactory.Create(data, "retry", Vector2.Zero, 0, Vector2.Zero, store, false, null);
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(ship);
        try { Assert.That(ship.EquipmentController.ItemStore, Is.SameAs(store)); }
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
            new StartLoadout().Equip(assembled, assembled.InventoryController);
            assembled.ShipRuntime.SetFaction(1);
            owner.AssignShip(assembled);
        });
        var replica = ShipFactory.Create(definition, "replica", Vector2.One, 0, Vector2.Zero, store, false);
        try
        {
            Assert.That(ship.Definition, Is.SameAs(definition));
            Assert.That(replica.Definition, Is.SameAs(definition));
            Assert.Throws<InvalidOperationException>(() => ship.Definition = definition);
            Assert.That(owner.ControlledShip, Is.SameAs(ship));
            Assert.That(ship.InventoryController.ItemStore, Is.SameAs(store));
            Assert.That(ship.EquipmentController.ItemStore, Is.SameAs(store));
            Assert.That(ship.ShipRuntime.CaptureState().Initialized, Is.True);
            Assert.That(ship.ShipRuntime.Health.Current, Is.EqualTo(ship.ShipRuntime.Health.Capacity));
            Assert.That(ship.ShipRuntime.Shield.Current, Is.EqualTo(ship.ShipRuntime.Shield.Capacity));
            Assert.That(ship.ShipWeaponController.Count, Is.GreaterThan(0));
            Assert.That(ship.MovementConfigurationRevision, Is.EqualTo(ship.ShipRuntime.ConfigurationRevision));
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
                new StartLoadout().Equip(assembled, assembled.InventoryController);
                throw new ArgumentException("initializer failed");
            }));
        Assert.That(error!.InnerException, Is.TypeOf<ArgumentException>());
        Assert.That(owner.ControlledShip, Is.Null);
        Assert.That(store.IsEmpty, Is.True);
    }
}
