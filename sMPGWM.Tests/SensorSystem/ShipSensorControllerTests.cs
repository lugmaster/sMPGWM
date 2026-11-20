using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.SensorSystem;

[Category("Godot")]
public sealed class ShipSensorControllerTests
{
    private GameWorld _world = null!;
    private ShipController _observer = null!;
    private ShipSensorController _sensors = null!;
    [SetUp]
    public void SetUp()
    {
        _world = new GameWorld { AuthoritativeItems = true, Loadout = new DevelopmentLoadout() };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(_world);
        _world.ApproveSpawn(1, PlayerStartupData.Create());
        _observer = _world.Players[1].ControlledShip!;
        _observer.GlobalPosition = Vector2.Zero;
        Remove(2);
        Equip("basic_radar", 15);
        Equip("basic_scanner", 16);
        Assert.That(_observer.Runtime.PoweredSystemsAvailable, Is.True);
        _sensors = new(_world);
        _sensors.Bind(_observer);
    }
    [TearDown]
    public void TearDown() { _sensors.Dispose(); _world.Clear(); _world.Free(); _world.Dispose(); }
    private void Equip(string id, int slot)
    {
        var inventory = _observer.Inventory.Container;
        for (var i = 0; i < inventory.Entities.Length; i++)
        {
            if (inventory.Entities[i] is not { } item || item.DefinitionId != id) continue;
            Assert.That(_world.Items.TransferItem(item.Id, new(inventory.Id, i), new(_observer.Equipment.Container.Id, slot),
                inventory.Revision, _observer.Equipment.Revision, _observer.Equipment.Snapshot.Slots[slot]?.Id), Is.EqualTo(TransferResult.Success));
            return;
        }
        Assert.Fail("Missing fixture item " + id);
    }
    private ShipController Spawn(int id, float distance, bool allied = false)
    {
        var ship = _world.SpawnEntity(new EntitySpawnRecord(id.ToString("D32"), "fighter", new(distance, 0), 0, Vector2.Zero));
        ship.Runtime.SetFaction(allied ? 1 : 2);
        return ship;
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
            Remove(15);
            radar._Process(.1);
            Assert.That(readout.Text, Is.EqualTo("No radar equipped"));
            Equip("basic_radar", 15);
            radar._Process(.1);
            Assert.That(readout.Text, Is.Empty);
            var disrupted = new Scripts.ConditionSystem.ConditionDefinition("disrupted", "Disrupted", "");
            _observer.Runtime.SetCondition(disrupted, true);
            radar._Process(.1);
            Assert.That(readout.Text, Is.EqualTo("Radar offline: disrupted"));
            _observer.Runtime.SetCondition(disrupted, false);
            Remove(3);
            Assert.That(_observer.Runtime.EnergyDepleted, Is.True);
            radar._Process(.1);
            Assert.That(readout.Text, Is.EqualTo("Radar offline: no power"));
        }
        finally { radar.Free(); }
    }

    [Test]
    public void RadarAndScannerHaveIndependentInclusiveRangesAndDoNotAutoselectOnReturn()
    {
        var target = Spawn(2, 1000);
        _sensors.Refresh();
        Assert.That(_sensors.ContactCount, Is.EqualTo(1));
        Assert.That(_sensors.SelectedTarget, Is.Null);
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.ScanTarget, Is.SameAs(target));
        target.GlobalPosition = new(1000.25f, 0);
        _sensors.Refresh();
        Assert.That(_sensors.SelectedTarget, Is.SameAs(target));
        Assert.That(_sensors.ScanTarget, Is.Null);
        target.GlobalPosition = new(1000, 0);
        _sensors.Refresh();
        Assert.That(_sensors.ScanTarget, Is.SameAs(target));
        target.GlobalPosition = new(1500, 0);
        _sensors.Refresh();
        Assert.That(_sensors.SelectedTarget, Is.SameAs(target));
        target.GlobalPosition = new(1500.25f, 0);
        _sensors.Refresh();
        Assert.That(_sensors.ContactCount, Is.Zero);
        Assert.That(_sensors.SelectedTarget, Is.Null);
        target.GlobalPosition = Vector2.Zero;
        _sensors.Refresh();
        Assert.That(_sensors.ContactCount, Is.EqualTo(1));
        Assert.That(_sensors.SelectedTarget, Is.Null);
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
        middle.Runtime.SetFaction(1);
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
        target.Runtime.SetHealthCurrent(0);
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
    public void SensorRemovalAndPowerLossHaveIndependentSelectionEffects()
    {
        var target = Spawn(2, 20);
        _sensors.HandleSelection(false, true);
        Remove(16);
        Assert.That(_sensors.SelectedTarget, Is.SameAs(target));
        Assert.That(_sensors.ScanTarget, Is.Null);
        Assert.That(ShipSensorController.CanScan(_observer, target), Is.False);
        Equip("basic_scanner", 16);
        Assert.That(_sensors.ScanTarget, Is.SameAs(target));
        _observer.Runtime.SetHealthCurrent(0);
        Assert.That(_sensors.SelectedTarget, Is.Null);
        Assert.That(_sensors.ContactCount, Is.Zero);
    }
    [Test]
    public void ScannerWithoutRadarCannotDetectAndUnbindClearsEverything()
    {
        Spawn(2, 20);
        Remove(15);
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.ContactCount, Is.Zero);
        Assert.That(_sensors.ScanTarget, Is.Null);
        Equip("basic_radar", 15);
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.ScanTarget, Is.Not.Null);
        _sensors.Bind(null);
        Assert.That(_sensors.Observer, Is.Null);
        Assert.That(_sensors.SelectedTarget, Is.Null);
        Assert.That(_sensors.ContactCount, Is.Zero);
    }
    private void Remove(int slot)
    {
        var equipment = _observer.Equipment.Container;
        var inventory = _observer.Inventory.Container;
        var destination = -1;
        for (var i = 0; i < inventory.Entities.Length; i++) if (inventory.Entities[i] == null) { destination = i; break; }
        Assert.That(destination, Is.GreaterThanOrEqualTo(0));
        Assert.That(_world.Items.TransferItem(equipment.Entities[slot]!.Id, new(equipment.Id, slot), new(inventory.Id, destination),
            equipment.Revision, inventory.Revision), Is.EqualTo(TransferResult.Success));
    }

    [Test]
    public void DisruptionClearsImmediatelyAndRecoveryRequiresExplicitSelection()
    {
        var target = Spawn(2, 20);
        _sensors.HandleSelection(false, true);
        var disrupted = new Scripts.ConditionSystem.ConditionDefinition("disrupted", "Disrupted", "");
        _observer.Runtime.SetCondition(disrupted, true);
        Assert.That(_sensors.ContactCount, Is.Zero);
        Assert.That(_sensors.SelectedTarget, Is.Null);
        Assert.That(_sensors.ScanTarget, Is.Null);
        _observer.Runtime.SetCondition(disrupted, false);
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
        Equip("advanced_radar", 15);
        Assert.That(_sensors.ContactCount, Is.EqualTo(1));
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.SelectedTarget, Is.SameAs(target));
        Assert.That(_sensors.ScanTarget, Is.Null);
        Equip("basic_radar", 15);
        Assert.That(_sensors.SelectedTarget, Is.Null);
        Assert.That(_sensors.ContactCount, Is.Zero);
    }
}
