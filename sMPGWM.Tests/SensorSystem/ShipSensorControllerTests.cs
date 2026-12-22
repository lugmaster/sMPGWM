using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.SensorSystem;

[Category("Godot")]
public sealed class ShipSensorControllerTests
{
    private TestWorldContext _context = null!;
    private GameWorld _world = null!;
    private ShipController _observer = null!;
    private ShipSensorController _sensors = null!;
    private SynchronousAsteroidPreparation _asteroidPreparation = null!;
    [SetUp]
    public void SetUp()
    {
        _asteroidPreparation = new SynchronousAsteroidPreparation();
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
            _asteroidPreparation.Dispose();
            throw;
        }
    }

    [TearDown]
    public void TearDown()
    {
        try { _sensors.Dispose(); }
        finally { _context.Dispose(); _asteroidPreparation.Dispose(); }
    }

    private int SensorSlot => _observer.EquipmentController.FindSlot("radar_scanner");
    private float RadarRange => (float)_sensors.Range;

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

    private (AsteroidInstanceRecord Record, Vector2 Hit) InstallAsteroid()
    {
        var assets = AsteroidRuntimeTestData.Assets();
        var preset = assets.Definitions.Fields[0];
        var appearanceIndex = -1;
        var resourceIndex = -1;
        foreach (var appearance in assets.Definitions.Appearances)
        {
            if (appearance.AtlasId != preset.AtlasId || appearance.ArchetypeId != preset.ArchetypeId) continue;
            if (appearance.TypeId == "plain" && appearanceIndex < 0) appearanceIndex = appearance.CatalogueIndex;
            if (appearance.TypeId != "plain" && resourceIndex < 0) resourceIndex = appearance.CatalogueIndex;
        }
        Assert.That(appearanceIndex, Is.GreaterThanOrEqualTo(0));
        var record = new AsteroidInstanceRecord(1, 1, appearanceIndex, new(500, 0), 0.7f);
        _world.InstallAsteroids(assets, new AsteroidFieldLayout(1, 3,
            [new AsteroidFieldRecord(1, 0, record.Position, 2) { Radius = 1500 }],
            [record, new AsteroidInstanceRecord(2, 1, resourceIndex, new(800, 0), 0)]));
        for (var i = 0; i < 100 && !_world.IsAsteroidFieldReady(1); i++) _world._Process(0);
        Assert.That(_world.IsAsteroidFieldReady(1), Is.True);
        var points = assets.Appearances[appearanceIndex].Shapes[0].Points;
        var hit = Vector2.Zero;
        foreach (var point in points) hit += point;
        return (record, new Transform2D(record.Rotation, record.Position) * (hit / points.Length));
    }

    [Test]
    public void OnlyTheFirstScannableHitFromTheObserverFillsAnEmptySelection()
    {
        var first = Spawn(2, 400);
        var nearer = Spawn(3, 100);
        var dead = Spawn(4, 200);
        dead.ShipRuntime.SetHealthCurrent(0);
        var hidden = _world.SpawnHostileShip("alien_fighter", new(300, 0), 0, 2);
        hidden.ShipRuntime.StartCloak("cloak", 1, 1, 0, 0, null);
        var changes = 0;
        _sensors.SelectionChanged += () => changes++;
        _sensors.SelectFirstHit(nearer, first);
        _sensors.SelectFirstHit(_observer, _observer);
        _sensors.SelectFirstHit(_observer, dead);
        _sensors.SelectFirstHit(_observer, hidden);
        _sensors.SelectFirstHit(_observer, Spawn(5, RadarRange + 1));
        Assert.That(_sensors.SelectedTarget, Is.Null);
        _sensors.SelectFirstHit(_observer, first);
        _sensors.SelectFirstHit(_observer, nearer);
        Assert.That(_sensors.ScanTarget, Is.SameAs(first));
        Assert.That(changes, Is.EqualTo(1));
        _sensors.SelectAt(nearer.DisplayedPosition);
        _sensors.SelectFirstHit(_observer, first);
        Assert.That(_sensors.ScanTarget, Is.SameAs(nearer));
        _sensors.SelectAt(new(0, 1000));
        _sensors.SelectFirstHit(_observer, first);
        Assert.That(_sensors.ScanTarget, Is.SameAs(first));
    }

    [Test]
    public void WeaponHitsLeaveAsteroidSelectionIntactAndRequireAnOnlineScanner()
    {
        var (asteroid, hit) = InstallAsteroid();
        var ship = Spawn(2, -500);
        _sensors.SelectAt(hit);
        _sensors.SelectFirstHit(_observer, ship);
        Assert.That(_sensors.SelectedTarget?.Asteroid, Is.SameAs(asteroid));
        Remove(SensorSlot);
        _sensors.SelectFirstHit(_observer, ship);
        Assert.That(_sensors.SelectedTarget, Is.Null);
    }

    [Test]
    public void DirectClicksReplaceShipsAndAsteroidsWithoutAddingAsteroidsToContacts()
    {
        var (asteroid, hit) = InstallAsteroid();
        var ship = Spawn(2, -500);
        _sensors.SelectAt(ship.DisplayedPosition);
        Assert.That(_sensors.SelectedTarget?.Ship, Is.SameAs(ship));
        _sensors.SelectAt(hit);
        Assert.That(_sensors.SelectedTarget?.Asteroid, Is.SameAs(asteroid));
        Assert.That(_sensors.ScanTarget, Is.Null);
        Assert.That(_sensors.ContactCount, Is.EqualTo(1));
        var selection = _sensors.SelectedTarget;
        var notifications = 0;
        _sensors.SelectionChanged += () => notifications++;
        _sensors.SelectAt(hit);
        Assert.That(_sensors.SelectedTarget, Is.SameAs(selection));
        Assert.That(notifications, Is.Zero);
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.SelectedTarget?.Ship, Is.SameAs(ship));
        _sensors.SelectAt(new(0, 1000));
        Assert.That(_sensors.SelectedTarget, Is.Null);
        Assert.That(_sensors.ScanTarget, Is.Null);
    }

    [Test]
    public void AsteroidSelectionRequiresRangeAndPowerAndDoesNotReturnAutomatically()
    {
        var (asteroid, hit) = InstallAsteroid();
        _sensors.SelectAt(hit);
        Assert.That(_sensors.SelectedTarget?.Asteroid, Is.SameAs(asteroid));
        _observer.GlobalPosition = asteroid.Position - Vector2.Right * (RadarRange + 1);
        _sensors.Refresh();
        Assert.That(_sensors.SelectedTarget, Is.Null);
        _sensors.SelectAt(hit);
        Assert.That(_sensors.SelectedTarget, Is.Null);
        _observer.GlobalPosition = Vector2.Zero;
        _sensors.Refresh();
        Assert.That(_sensors.SelectedTarget, Is.Null);
        _sensors.SelectAt(hit);
        var disrupted = new Scripts.ConditionSystem.ConditionDefinition("disrupted", "Disrupted", "");
        _observer.ShipRuntime.SetCondition(disrupted, true);
        Assert.That(_sensors.SelectedTarget, Is.Null);
        _sensors.SelectAt(hit);
        Assert.That(_sensors.SelectedTarget, Is.Null);
        _observer.ShipRuntime.SetCondition(disrupted, false);
        Assert.That(_sensors.SelectedTarget, Is.Null);
    }

    [Test]
    public void DepletionRespawnAndWorldPopulationReplacementInvalidateAsteroidSelection()
    {
        var (asteroid, hit) = InstallAsteroid();
        _sensors.SelectAt(hit);
        var state = _world.GetAsteroidMiningState(asteroid.InstanceId).Snapshot;
        var depleted = state with { CurrentHardness = 0, ProcessedThreshold = 10, Active = false,
            DepletionTick = 10800, Revision = state.Revision + 1 };
        Assert.That(_world.ApplyAsteroidMining(depleted), Is.True);
        _sensors.Refresh();
        Assert.That(_sensors.SelectedTarget, Is.Null);
        _sensors.SelectAt(hit);
        Assert.That(_sensors.SelectedTarget, Is.Null);
        var records = _world.CaptureAsteroidField(1);
        var snapshots = _world.CaptureAsteroidMining(1);
        for (var i = 0; i < snapshots.Length; i++)
            snapshots[i] = snapshots[i] with { Generation = state.Generation + 1, Revision = 1,
                CurrentHardness = snapshots[i].InitialHardness, Active = true, ProcessedThreshold = 0, DepletionTick = -1 };
        _world.ClearAsteroids();
        _world.AuthoritativeItems = false;
        _world.InstallAsteroidFieldAsync(AsteroidRuntimeTestData.Assets(), records, snapshots,
            () => Task.CompletedTask, CancellationToken.None).GetAwaiter().GetResult();
        Assert.That(_world.MarkAsteroidFieldSynchronized(1, snapshots[0].Generation), Is.True);
        _sensors.Refresh();
        Assert.That(_sensors.SelectedTarget, Is.Null);
        _sensors.SelectAt(hit);
        Assert.That(_sensors.SelectedTarget?.AsteroidGeneration, Is.EqualTo(state.Generation + 1));
        var assets = _world.AsteroidAssets!;
        var layout = _world.CaptureAsteroidField(1);
        _world.ClearAsteroids();
        _world.InstallAsteroids(assets, layout);
        _sensors.Refresh();
        Assert.That(_sensors.SelectedTarget, Is.Null);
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
        target.GlobalPosition = new(RadarRange + .25f, 0);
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
            Assert.That(_observer.ShipRuntime.TrySpendEnergy(_observer.ShipRuntime.Energy.Current), Is.True);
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
        var target = Spawn(2, RadarRange);
        _sensors.Refresh();
        Assert.That(_sensors.ContactCount, Is.EqualTo(1));
        Assert.That(_sensors.SelectedTarget, Is.Null);
        Assert.That(ShipSensorController.CanScan(_observer, target), Is.True);
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.SelectedTarget?.Ship, Is.SameAs(target));
        Assert.That(_sensors.ScanTarget, Is.SameAs(target));
        target.GlobalPosition = new(RadarRange + .25f, 0);
        _sensors.Refresh();
        Assert.That(_sensors.ContactCount, Is.Zero);
        Assert.That(_sensors.SelectedTarget, Is.Null);
        Assert.That(_sensors.ScanTarget, Is.Null);
        Assert.That(ShipSensorController.CanScan(_observer, target), Is.False);
        target.GlobalPosition = new(RadarRange, 0);
        _sensors.Refresh();
        Assert.That(_sensors.ContactCount, Is.EqualTo(1));
        Assert.That(_sensors.SelectedTarget, Is.Null);
        Assert.That(_sensors.ScanTarget, Is.Null);
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.ScanTarget, Is.SameAs(target));
    }
    [Test]
    public void NeutralContactsRemainClickableWithoutEnteringEnemyOrAllyCycles()
    {
        var neutral = Spawn(2, 100);
        neutral.ShipRuntime.SetFaction(0);
        var enemy = Spawn(3, 300);
        var ally = Spawn(4, 500, true);
        _sensors.SelectAt(neutral.DisplayedPosition);
        Assert.That(_sensors.ScanTarget, Is.SameAs(neutral));
        Assert.That(_sensors.ContactCount, Is.EqualTo(3));
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.ScanTarget, Is.SameAs(enemy));
        _sensors.HandleSelection(false, false);
        Assert.That(_sensors.ScanTarget, Is.SameAs(enemy));
        _sensors.HandleSelection(true, false);
        Assert.That(_sensors.ScanTarget, Is.SameAs(ally));
    }

    [Test]
    public void NearestTiesAndCyclesUseStableIdentityAndKeepSelectionWhenCategoryEmpty()
    {
        var last = Spawn(4, 20);
        var first = Spawn(2, 20);
        var middle = Spawn(3, 30);
        _sensors.HandleSelection(false, false);
        Assert.That(_sensors.SelectedTarget?.Ship, Is.SameAs(first));
        _sensors.HandleSelection(false, false);
        Assert.That(_sensors.SelectedTarget?.Ship, Is.SameAs(middle));
        _sensors.HandleSelection(false, false);
        Assert.That(_sensors.SelectedTarget?.Ship, Is.SameAs(last));
        _sensors.HandleSelection(false, false);
        Assert.That(_sensors.SelectedTarget?.Ship, Is.SameAs(first));
        _sensors.HandleSelection(true, true);
        Assert.That(_sensors.SelectedTarget?.Ship, Is.SameAs(first));
        middle.GlobalPosition = new(10, 0);
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.SelectedTarget?.Ship, Is.SameAs(middle));
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.SelectedTarget?.Ship, Is.SameAs(middle));
        middle.ShipRuntime.SetFaction(1);
        _sensors.HandleSelection(true, false);
        Assert.That(_sensors.SelectedTarget?.Ship, Is.SameAs(middle));
        _sensors.HandleSelection(false, false);
        Assert.That(_sensors.SelectedTarget?.Ship, Is.SameAs(first));
    }
    [TestCase(false)]
    [TestCase(true)]
    public void HostileDeathSelectsTheNearestRemainingContactInOneNotification(bool replicated)
    {
        var target = Spawn(2, 20);
        var farther = Spawn(3, 500);
        Spawn(4, 60, true);
        Spawn(5, 70).ShipRuntime.SetFaction(0);
        var hidden = _world.SpawnHostileShip("alien_fighter", new(90, 0), 0, 2);
        hidden.ShipRuntime.StartCloak("cloak", 1, 1, 0, 0, null);
        Assert.That(hidden.ShipRuntime.IsCloaked, Is.True);
        var departing = Spawn(7, 100);
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.ScanTarget, Is.SameAs(target));
        departing.GlobalPosition = new(RadarRange + 100, 0);
        var tied = Spawn(9, -200);
        var nearest = Spawn(8, 200);
        var selections = new List<ShipController?>();
        _sensors.SelectionChanged += () => selections.Add(_sensors.ScanTarget);
        if (replicated)
        {
            var source = Spawn(10, RadarRange + 200);
            source.ShipRuntime.SetHealthCurrent(0);
            var update = new ShipGameplaySyncState();
            source.CaptureGameplaySyncState(update);
            Assert.That(target.ApplyGameplaySyncState(update), Is.True);
        }
        else target.ShipRuntime.SetHealthCurrent(0);
        Assert.That(selections, Is.EqualTo(new[] { nearest }));
        _world.DestroyEntity(target.EntityId);
        _sensors.Refresh();
        Assert.That(selections, Has.Count.EqualTo(1));
        nearest.ShipRuntime.SetHealthCurrent(0);
        Assert.That(_sensors.ScanTarget, Is.SameAs(tied));
        tied.ShipRuntime.SetHealthCurrent(0);
        Assert.That(_sensors.ScanTarget, Is.SameAs(farther));
        farther.ShipRuntime.SetHealthCurrent(0);
        Assert.That(_sensors.SelectedTarget, Is.Null);
        departing.GlobalPosition = Vector2.Right * 100;
        _sensors.Refresh();
        Assert.That(_sensors.SelectedTarget, Is.Null);
    }

    [TestCase("ally")]
    [TestCase("neutral")]
    [TestCase("deselection")]
    [TestCase("cloak")]
    [TestCase("range")]
    [TestCase("despawn")]
    public void OnlyDestructionOfASelectedHostileRetargets(string reason)
    {
        var target = reason == "cloak" ? _world.SpawnHostileShip("alien_fighter", new(200, 0), 0, 2)
            : Spawn(2, 200, reason == "ally");
        if (reason == "neutral") target.ShipRuntime.SetFaction(0);
        Spawn(3, 500);
        if (reason == "cloak") _sensors.HandleSelection(false, true);
        else _sensors.SelectAt(target.DisplayedPosition);
        Assert.That(_sensors.ScanTarget, Is.SameAs(target));
        switch (reason)
        {
            case "deselection": _sensors.SelectAt(new(0, 1000)); break;
            case "cloak": target.ShipRuntime.StartCloak("cloak", 1, 1, 0, 0, null); break;
            case "range": target.GlobalPosition = new(RadarRange + 50, 0); break;
            case "despawn": _world.DestroyEntity(target.EntityId); break;
        }
        _sensors.Refresh();
        if (reason != "despawn") target.ShipRuntime.SetHealthCurrent(0);
        Assert.That(_sensors.SelectedTarget, Is.Null);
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
        Assert.That(_sensors.SelectedTarget?.Ship, Is.SameAs(replacement));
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
        Assert.That(_observer.ShipRuntime.TrySpendEnergy(_observer.ShipRuntime.Energy.Current), Is.True);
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
    [Test]
    public void UniverseWideWaypointDoesNotChangeShipSelectionOrScannerNotifications()
    {
        var target = Spawn(2, 1000);
        _sensors.SelectAt(target.DisplayedPosition);
        var selected = _sensors.SelectedTarget;
        var changes = 0;
        var selections = 0;
        var waypointChanges = 0;
        _sensors.Changed += () => changes++;
        _sensors.SelectionChanged += () => selections++;
        _sensors.WaypointChanged += () => waypointChanges++;
        var destination = new Vector2(10000000, -10000000);
        Assert.That(_sensors.SetWaypoint(destination), Is.True);
        Assert.That(_sensors.Waypoint?.Position, Is.EqualTo(destination));
        Assert.That(_sensors.Waypoint?.CelestialIndex, Is.EqualTo(-1));
        Assert.That(_sensors.SelectedTarget, Is.SameAs(selected));
        Assert.That(_sensors.ScanTarget, Is.SameAs(target));
        Assert.That(_sensors.ContactCount, Is.EqualTo(1));
        Assert.That(changes, Is.Zero);
        Assert.That(selections, Is.Zero);
        Assert.That(waypointChanges, Is.EqualTo(1));
        _sensors.SetWaypoint(destination);
        _sensors.Refresh();
        Assert.That(waypointChanges, Is.EqualTo(1));
        Assert.That(changes, Is.Zero);
        _sensors.ClearWaypoint();
        Assert.That(_sensors.Waypoint, Is.Null);
        Assert.That(_sensors.SelectedTarget, Is.SameAs(selected));
        Assert.That(waypointChanges, Is.EqualTo(2));
        _sensors.ClearWaypoint();
        Assert.That(waypointChanges, Is.EqualTo(2));
    }

    [Test]
    public void CelestialWaypointUsesManifestCentreWithoutRangeOrDiscoveryRestriction()
    {
        Assert.That(_sensors.SetCelestialWaypoint(0), Is.False);
        var universe = UniverseGenerator.GenerateDefault();
        _world.InstallUniverse(universe);
        Array.Clear(_world.DiscoveredCelestials);
        var index = universe.Bodies.Length - 1;
        Assert.That(_observer.GlobalPosition.DistanceTo(universe.Bodies[index].Position), Is.GreaterThan(_sensors.Range));
        Assert.That(_sensors.SetCelestialWaypoint(index), Is.True);
        var waypoint = _sensors.Waypoint;
        Assert.That(waypoint?.Position, Is.EqualTo(universe.Bodies[index].Position));
        Assert.That(waypoint?.CelestialIndex, Is.EqualTo(index));
        Assert.That(_sensors.SetCelestialWaypoint(-1), Is.False);
        Assert.That(_sensors.SetCelestialWaypoint(universe.Bodies.Length), Is.False);
        Assert.That(_sensors.SetWaypoint(new Vector2(float.NaN, 0)), Is.False);
        Assert.That(_sensors.SetWaypoint(new Vector2(0, float.PositiveInfinity)), Is.False);
        Assert.That(_sensors.Waypoint, Is.EqualTo(waypoint));
        Assert.That(_sensors.SelectedTarget, Is.Null);
        Assert.That(_sensors.ScanTarget, Is.Null);
    }

    [Test]
    public void WaypointRequiresPoweredScannerButSurvivesOfflineRebindingAndClearsWithSession()
    {
        var destination = new Vector2(1000000, 2000000);
        Assert.That(_sensors.SetWaypoint(destination), Is.True);
        var waypoint = _sensors.Waypoint;
        Remove(SensorSlot);
        Assert.That(_sensors.IsAvailable, Is.False);
        Assert.That(_sensors.SetWaypoint(Vector2.Zero), Is.False);
        Assert.That(_sensors.Waypoint, Is.EqualTo(waypoint));
        Equip("basic_radar_scanner", SensorSlot);
        var disrupted = new Scripts.ConditionSystem.ConditionDefinition("disrupted", "Disrupted", "");
        _observer.ShipRuntime.SetCondition(disrupted, true);
        Assert.That(_sensors.SetWaypoint(Vector2.Zero), Is.False);
        Assert.That(_sensors.Waypoint, Is.EqualTo(waypoint));
        _observer.ShipRuntime.SetCondition(disrupted, false);
        Assert.That(_sensors.IsAvailable, Is.True);
        _sensors.Bind(null);
        Assert.That(_sensors.Waypoint, Is.EqualTo(waypoint));
        Assert.That(_sensors.SetWaypoint(Vector2.Zero), Is.False);
        _sensors.Bind(_observer);
        Assert.That(_sensors.Waypoint, Is.EqualTo(waypoint));
        _observer.ShipRuntime.SetHealthCurrent(0);
        Assert.That(_sensors.IsAvailable, Is.False);
        Assert.That(_sensors.Waypoint, Is.EqualTo(waypoint));
        _observer.ResetForRespawn(Vector2.Zero, 0);
        _sensors.Refresh();
        Assert.That(_sensors.IsAvailable, Is.True);
        Assert.That(_sensors.Waypoint, Is.EqualTo(waypoint));
        _sensors.Dispose();
        Assert.That(_sensors.Waypoint, Is.Null);
        Assert.That(_sensors.SetWaypoint(destination), Is.False);
    }

    [Test]
    public void WaypointLeavesAsteroidSelectionAndScannerPresentationIntact()
    {
        var (asteroid, hit) = InstallAsteroid();
        _sensors.SelectAt(hit);
        var selected = _sensors.SelectedTarget;
        var scanner = GD.Load<PackedScene>("res://scenes/ui/player_hud/scanner_control.tscn").Instantiate<ScannerControl>();
        _world.AddChild(scanner);
        try
        {
            scanner.Size = new(256, 256);
            scanner.Bind(_sensors, null);
            scanner._Process(.1);
            var image = scanner.GetNode<TextureRect>("ScannerImage");
            var stats = scanner.GetNode<Label>("Stats");
            var texture = image.Texture;
            var text = stats.Text;
            Assert.That(texture, Is.Not.Null);
            Assert.That(_sensors.SetWaypoint(new Vector2(1000000, 1000000)), Is.True);
            scanner._Process(.1);
            Assert.That(_sensors.SelectedTarget, Is.SameAs(selected));
            Assert.That(_sensors.SelectedTarget?.Asteroid, Is.SameAs(asteroid));
            Assert.That(_sensors.ScanTarget, Is.Null);
            Assert.That(image.Texture, Is.SameAs(texture));
            Assert.That(stats.Text, Is.EqualTo(text));
            Assert.That(image.Visible, Is.True);
            _sensors.ClearWaypoint();
            scanner._Process(.1);
            Assert.That(image.Texture, Is.SameAs(texture));
            Assert.That(stats.Text, Is.EqualTo(text));
            _sensors.SelectAt(new Vector2(0, 1000));
            Assert.That(_sensors.SetWaypoint(new Vector2(2000000, 2000000)), Is.True);
            scanner._Process(.1);
            Assert.That(image.Texture, Is.Null);
            Assert.That(stats.Visible, Is.False);
        }
        finally { scanner.Free(); }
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
        var target = Spawn(2, RadarRange + 1);
        Assert.That(_sensors.ContactCount, Is.Zero);
        Equip("advanced_radar_scanner", SensorSlot);
        Assert.That(_sensors.ContactCount, Is.EqualTo(1));
        _sensors.HandleSelection(false, true);
        Assert.That(_sensors.SelectedTarget?.Ship, Is.SameAs(target));
        Assert.That(_sensors.ScanTarget, Is.SameAs(target));
        Assert.That(ShipSensorController.CanScan(_observer, target), Is.True);
        Equip("basic_radar_scanner", SensorSlot);
        Assert.That(_sensors.SelectedTarget, Is.Null);
        Assert.That(_sensors.ScanTarget, Is.Null);
        Assert.That(_sensors.ContactCount, Is.Zero);
        Assert.That(ShipSensorController.CanScan(_observer, target), Is.False);
    }
}
