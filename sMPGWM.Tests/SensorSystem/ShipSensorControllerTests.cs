using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.SensorSystem;

[Category("Godot")]
public sealed class ShipSensorControllerTests
{
    private TestWorldContext _context = null!;
    private GameWorld _world = null!;
    private ShipController _observer = null!;
    private ShipSensorController _sensors = null!;
    [SetUp]
    public void SetUp()
    {
        _context = new TestWorldContext(new DevelopmentLoadout());
        _world = _context.GameWorld;
        try
        {
            _world.ApproveSpawn(1, PlayerStartupData.Create());
            _observer = _world.Players[1].ControlledShip!;
            _observer.GlobalPosition = Vector2.Zero;
            Remove(_observer.EquipmentController.FindSlot("shield_generator"));
            Equip("basic_radar_scanner", SensorSlot);
            Assert.That(_observer.ShipRuntime.PoweredSystemsAvailable, Is.True);
            _sensors = new(_world);
            _sensors.Bind(_observer);
        }
        catch
        {
            _sensors?.Dispose();
            _context.Dispose();
            throw;
        }
    }

    [TearDown]
    public void TearDown()
    {
        try { _sensors.Dispose(); }
        finally { _context.Dispose(); }
    }

    private int SensorSlot => _observer.EquipmentController.FindSlot("radar_scanner");

    private void Equip(string id, int slot)
    {
        var inventory = _observer.InventoryController.ItemContainer;
        for (var i = 0; i < inventory.Entities.Length; i++)
        {
            if (inventory.Entities[i] is not { } item || item.DefinitionId != id) continue;
            Assert.That(_world.ItemStore.TransferItem(item.Id, new(inventory.Id, i), new(_observer.EquipmentController.ItemContainer.Id, slot),
                inventory.Revision, _observer.EquipmentController.Revision, _observer.EquipmentController.EquipmentSnapshot.Slots[slot]?.Id), Is.EqualTo(TransferResult.Success));
            return;
        }
        Assert.Fail("Missing fixture item " + id);
    }
    private ShipController Spawn(int id, float distance, bool allied = false)
    {
        var ship = _world.SpawnEntity(new EntitySpawnRecord(id.ToString("D32"), "fighter", new(distance, 0), 0, Vector2.Zero));
        ship.ShipRuntime.SetFaction(allied ? 1 : 2);
        return ship;
    }
    [Test]
    public void UnchangedRefreshDoesNotNotifyAndRangeTransitionNotifiesSelection()
    {
        var target = Spawn(2, 1000);
        var changes = 0;
        var selections = 0;
        _sensors.Changed += () => changes++;
        _sensors.SelectionChanged += () => selections++;
        _sensors.Refresh();
        Assert.That(changes, Is.EqualTo(1));
        Assert.That(selections, Is.Zero);
        _sensors.Refresh();
        Assert.That(changes, Is.EqualTo(1));
        _sensors.HandleSelection(false, true);
        Assert.That(selections, Is.EqualTo(1));
        Assert.That(changes, Is.EqualTo(2));
        target.GlobalPosition = new(1500.25f, 0);
        _sensors.Refresh();
        Assert.That(_sensors.SelectedTarget, Is.Null);
        Assert.That(_sensors.ScanTarget, Is.Null);
        Assert.That(selections, Is.EqualTo(2));
        Assert.That(changes, Is.EqualTo(3));
        _sensors.Refresh();
        Assert.That(changes, Is.EqualTo(3));
    }

    [Test]
    public void RadarReadoutExplainsMissingEquipmentAndUnavailablePower()
    {
        var radar = new Scripts.UiSystem.HudSystem.RadarControl();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(radar);
        try
        {
            radar.Bind(_sensors);
            var readout = radar.GetNode<Label>("TargetReadout");
            Remove(SensorSlot);
            radar._Process(.1);
            Assert.That(readout.Text, Is.EqualTo("No radar scanner equipped"));
            Equip("basic_radar_scanner", SensorSlot);
            radar._Process(.1);
            Assert.That(readout.Text, Is.Empty);
            var disrupted = new Scripts.ConditionSystem.ConditionDefinition("disrupted", "Disrupted", "");
            _observer.ShipRuntime.SetCondition(disrupted, true);
            radar._Process(.1);
            Assert.That(readout.Text, Is.EqualTo("Radar scanner offline: disrupted"));
            _observer.ShipRuntime.SetCondition(disrupted, false);
            Remove(_observer.EquipmentController.FindSlot("reactor"));
            Assert.That(_observer.ShipRuntime.EnergyDepleted, Is.True);
            radar._Process(.1);
            Assert.That(readout.Text, Is.EqualTo("Radar scanner offline: no power"));
        }
        finally { radar.Free(); }
    }

    [Test]
    public void DetectionAndScanningShareInclusiveRangeAndDoNotAutoselectOnReturn()
    {
        var target = Spawn(2, 1500);
        _sensors.Refresh();
        Assert.That(_sensors.ContactCount, Is.EqualTo(1));
        Assert.That(_sensors.SelectedTarget, Is.Null);
        Assert.That(ShipSensorController.CanScan(_observer, target), Is.True);
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.SelectedTarget, Is.SameAs(target));
        Assert.That(_sensors.ScanTarget, Is.SameAs(target));
        target.GlobalPosition = new(1500.25f, 0);
        _sensors.Refresh();
        Assert.That(_sensors.ContactCount, Is.Zero);
        Assert.That(_sensors.SelectedTarget, Is.Null);
        Assert.That(_sensors.ScanTarget, Is.Null);
        Assert.That(ShipSensorController.CanScan(_observer, target), Is.False);
        target.GlobalPosition = new(1500, 0);
        _sensors.Refresh();
        Assert.That(_sensors.ContactCount, Is.EqualTo(1));
        Assert.That(_sensors.SelectedTarget, Is.Null);
        Assert.That(_sensors.ScanTarget, Is.Null);
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.ScanTarget, Is.SameAs(target));
    }
    [Test]
    public void NearestTiesAndCyclesUseStableIdentityAndKeepSelectionWhenCategoryEmpty()
    {
        var last = Spawn(4, 20);
        var first = Spawn(2, 20);
        var middle = Spawn(3, 30);
        _sensors.HandleSelection(false, false);
        Assert.That(_sensors.SelectedTarget, Is.SameAs(first));
        _sensors.HandleSelection(false, false);
        Assert.That(_sensors.SelectedTarget, Is.SameAs(middle));
        _sensors.HandleSelection(false, false);
        Assert.That(_sensors.SelectedTarget, Is.SameAs(last));
        _sensors.HandleSelection(false, false);
        Assert.That(_sensors.SelectedTarget, Is.SameAs(first));
        _sensors.HandleSelection(true, true);
        Assert.That(_sensors.SelectedTarget, Is.SameAs(first));
        middle.GlobalPosition = new(10, 0);
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.SelectedTarget, Is.SameAs(middle));
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.SelectedTarget, Is.SameAs(middle));
        middle.ShipRuntime.SetFaction(1);
        _sensors.HandleSelection(true, false);
        Assert.That(_sensors.SelectedTarget, Is.SameAs(middle));
        _sensors.HandleSelection(false, false);
        Assert.That(_sensors.SelectedTarget, Is.SameAs(first));
    }
    [Test]
    public void DeathReleaseAndReusedEntityIdentityClearSelectionImmediately()
    {
        var target = Spawn(2, 20);
        _sensors.HandleSelection(false, true);
        target.ShipRuntime.SetHealthCurrent(0);
        Assert.That(_sensors.SelectedTarget, Is.Null);
        Assert.That(_sensors.ScanTarget, Is.Null);
        _world.DestroyEntity(target.EntityId);
        var replacement = Spawn(2, 20);
        _sensors.Refresh();
        Assert.That(_sensors.SelectedTarget, Is.Null);
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.SelectedTarget, Is.SameAs(replacement));
        _world.DestroyEntity(replacement.EntityId);
        Assert.That(_sensors.SelectedTarget, Is.Null);
    }
    [Test]
    public void SensorRemovalAndPowerLossClearSelection()
    {
        var target = Spawn(2, 20);
        _sensors.HandleSelection(false, true);
        Remove(SensorSlot);
        Assert.That(_sensors.SelectedTarget, Is.Null);
        Assert.That(_sensors.ScanTarget, Is.Null);
        Assert.That(_sensors.ContactCount, Is.Zero);
        Assert.That(ShipSensorController.CanScan(_observer, target), Is.False);
        Equip("basic_radar_scanner", SensorSlot);
        Assert.That(_sensors.ContactCount, Is.EqualTo(1));
        Assert.That(_sensors.SelectedTarget, Is.Null);
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.ScanTarget, Is.SameAs(target));
        Remove(_observer.EquipmentController.FindSlot("reactor"));
        Assert.That(_sensors.SelectedTarget, Is.Null);
        Assert.That(_sensors.ScanTarget, Is.Null);
        Assert.That(_sensors.ContactCount, Is.Zero);
        Assert.That(ShipSensorController.CanScan(_observer, target), Is.False);
    }
    [Test]
    public void MissingSensorCannotDetectAndUnbindClearsEverything()
    {
        Spawn(2, 20);
        Remove(SensorSlot);
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.ContactCount, Is.Zero);
        Assert.That(_sensors.ScanTarget, Is.Null);
        Equip("basic_radar_scanner", SensorSlot);
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.ScanTarget, Is.Not.Null);
        _sensors.Bind(null);
        Assert.That(_sensors.Observer, Is.Null);
        Assert.That(_sensors.SelectedTarget, Is.Null);
        Assert.That(_sensors.ContactCount, Is.Zero);
    }
    private void Remove(int slot)
    {
        var equipment = _observer.EquipmentController.ItemContainer;
        var inventory = _observer.InventoryController.ItemContainer;
        var destination = -1;
        for (var i = 0; i < inventory.Entities.Length; i++) if (inventory.Entities[i] == null) { destination = i; break; }
        Assert.That(destination, Is.GreaterThanOrEqualTo(0));
        Assert.That(_world.ItemStore.TransferItem(equipment.Entities[slot]!.Id, new(equipment.Id, slot), new(inventory.Id, destination),
            equipment.Revision, inventory.Revision), Is.EqualTo(TransferResult.Success));
    }

    [Test]
    public void DisruptionClearsImmediatelyAndRecoveryRequiresExplicitSelection()
    {
        var target = Spawn(2, 20);
        _sensors.HandleSelection(false, true);
        var disrupted = new Scripts.ConditionSystem.ConditionDefinition("disrupted", "Disrupted", "");
        _observer.ShipRuntime.SetCondition(disrupted, true);
        Assert.That(_sensors.ContactCount, Is.Zero);
        Assert.That(_sensors.SelectedTarget, Is.Null);
        Assert.That(_sensors.ScanTarget, Is.Null);
        _observer.ShipRuntime.SetCondition(disrupted, false);
        Assert.That(_sensors.ContactCount, Is.EqualTo(1));
        Assert.That(_sensors.SelectedTarget, Is.Null);
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.ScanTarget, Is.SameAs(target));
    }

    [Test]
    public void EquipmentRangeShrinkInvalidatesBeforeNextPollingStep()
    {
        var target = Spawn(2, 1800);
        Assert.That(_sensors.ContactCount, Is.Zero);
        Equip("advanced_radar_scanner", SensorSlot);
        Assert.That(_sensors.ContactCount, Is.EqualTo(1));
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.SelectedTarget, Is.SameAs(target));
        Assert.That(_sensors.ScanTarget, Is.SameAs(target));
        Assert.That(ShipSensorController.CanScan(_observer, target), Is.True);
        Equip("basic_radar_scanner", SensorSlot);
        Assert.That(_sensors.SelectedTarget, Is.Null);
        Assert.That(_sensors.ScanTarget, Is.Null);
        Assert.That(_sensors.ContactCount, Is.Zero);
        Assert.That(ShipSensorController.CanScan(_observer, target), Is.False);
    }
}
