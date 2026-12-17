using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.SensorSystem;

[Category("Godot")]
public sealed class AsteroidScannerHudTests
{
    [Test]
    public void AsteroidPreviewUsesReplicatedMiningValuesAndClearsWhenSwitchingTargets()
    {
        using var preparation = new SynchronousAsteroidPreparation();
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var observer = world.Players[1].ControlledShip!;
        observer.GlobalPosition = Vector2.Zero;
        var equipment = observer.EquipmentController.ItemContainer;
        var inventory = observer.InventoryController.ItemContainer;
        var shieldSlot = observer.EquipmentController.FindSlot("shield_generator");
        var free = -1;
        for (var i = 0; i < inventory.Entities.Length; i++)
            if (inventory.Entities[i] == null) { free = i; break; }
        Assert.That(free, Is.GreaterThanOrEqualTo(0));
        Assert.That(world.ItemStore.TransferItem(equipment.Entities[shieldSlot]!.Id, new(equipment.Id, shieldSlot),
            new(inventory.Id, free), equipment.Revision, inventory.Revision), Is.EqualTo(TransferResult.Success));
        Equip(world, observer, "basic_tool_fixture", "tool_fixture");
        Equip(world, observer, "mining_laser_mk1", "tool_1");

        var assets = AsteroidRuntimeTestData.Assets();
        var preset = assets.Definitions.Fields[0];
        var oreIndex = -1;
        var plainIndex = -1;
        foreach (var appearance in assets.Definitions.Appearances)
        {
            if (appearance.AtlasId != preset.AtlasId || appearance.ArchetypeId != preset.ArchetypeId) continue;
            if (appearance.TypeId == "ore_iron") oreIndex = appearance.CatalogueIndex;
            if (appearance.TypeId == "plain") plainIndex = appearance.CatalogueIndex;
        }
        Assert.That(oreIndex, Is.GreaterThanOrEqualTo(0));
        Assert.That(plainIndex, Is.GreaterThanOrEqualTo(0));
        var ore = new AsteroidInstanceRecord(1, 1, oreIndex, new(500, 0), .7f);
        var plain = new AsteroidInstanceRecord(2, 1, plainIndex, new(900, 0), 0);
        world.InstallAsteroids(assets, new AsteroidFieldLayout(1, 3,
            [new AsteroidFieldRecord(1, 0, new(700, 0), 2) { Radius = 1500 }], [ore, plain]));
        for (var i = 0; i < 100 && !world.IsAsteroidFieldReady(1); i++) world._Process(0);
        Assert.That(world.IsAsteroidFieldReady(1), Is.True);
        var state = new AsteroidMiningState(ore.InstanceId, 100, 100);
        Assert.That(world.ApplyAsteroidMining(state.Snapshot with { Revision = 2 }), Is.True);
        var points = assets.Appearances[oreIndex].Shapes[0].Points;
        var local = Vector2.Zero;
        foreach (var point in points) local += point;
        var hit = new Transform2D(ore.Rotation, ore.Position) * (local / points.Length);

        using var sensors = new ShipSensorController(world);
        sensors.Bind(observer);
        var scanner = GD.Load<PackedScene>("res://scenes/ui/player_hud/scanner_control.tscn").Instantiate<ScannerControl>();
        world.AddChild(scanner);
        try
        {
            scanner.Size = new(256, 256);
            scanner.Bind(sensors, null);
            sensors.SelectAt(hit);
            scanner._Process(.1);
            var image = scanner.GetNode<TextureRect>("ScannerImage");
            var stats = scanner.GetNode<Label>("Stats");
            Assert.That(image.Texture, Is.SameAs(assets.Appearances[oreIndex].Texture));
            Assert.That(image.Visible, Is.True);
            Assert.That(image.StretchMode, Is.EqualTo(TextureRect.StretchModeEnum.KeepAspectCentered));
            Assert.That(stats.Visible, Is.True);
            Assert.That(stats.Text, Does.Contain("Iron Asteroid").And.Contain("Iron Ore")
                .And.Contain("Hardness 100 / 100").And.Contain("Resources 100 / 100")
                .And.Contain("[Recoverable: 65 at 65%]"));
            Assert.That(scanner.GetNode<SubViewport>("ScannerViewport").RenderTargetUpdateMode,
                Is.EqualTo(SubViewport.UpdateMode.Disabled));
            Assert.That(scanner.IsVisibleInTree(), Is.True);

            state.Mine(50, 1, 65, 0, _ => true);
            Assert.That(world.ApplyAsteroidMining(state.Snapshot with { Revision = 3 }), Is.True);
            scanner._Process(.1);
            Assert.That(stats.Text, Does.Contain("Hardness 50 / 100").And.Contain("Resources 72.73 / 100")
                .And.Contain("[Recoverable: 48 at 65%]"));

            var ship = world.SpawnEntity(new EntitySpawnRecord("00000000000000000000000000000002", "fighter", new(-500, 0), 0, Vector2.Zero));
            sensors.SelectAt(ship.DisplayedPosition);
            scanner._Process(.1);
            Assert.That(sensors.SelectedTarget?.Ship, Is.SameAs(ship));
            Assert.That(scanner.Visible, Is.False);
            Assert.That(image.Texture, Is.Null);
            Assert.That(stats.Visible, Is.False);
            Assert.That(scanner.GetNode<Label>("DetailsPanel/Scroll/Details").Text, Is.Empty);
            sensors.SelectAt(hit);
            scanner._Process(.1);
            Assert.That(image.Texture, Is.Not.Null);
            Assert.That(scanner.IsVisibleInTree(), Is.True);
            sensors.SelectAt(new(0, 1000));
            Assert.That(image.Texture, Is.Null);
            Assert.That(stats.Visible, Is.False);
            Assert.That(scanner.Visible, Is.False);
            Assert.That(scanner.IsProcessing(), Is.False);
        }
        finally { scanner.Free(); }
    }

    private static void Equip(GameWorld world, ShipController observer, string definitionId, string slotKey)
    {
        var inventory = observer.InventoryController.ItemContainer;
        var equipment = observer.EquipmentController.ItemContainer;
        var slot = observer.EquipmentController.FindSlot(slotKey);
        for (var i = 0; i < inventory.Entities.Length; i++)
        {
            if (inventory.Entities[i] is not { } item || item.DefinitionId != definitionId) continue;
            Assert.That(world.ItemStore.TransferItem(item.Id, new(inventory.Id, i), new(equipment.Id, slot),
                inventory.Revision, equipment.Revision, equipment.Entities[slot]?.Id), Is.EqualTo(TransferResult.Success));
            return;
        }
        Assert.Fail("Missing fixture item " + definitionId);
    }
}
