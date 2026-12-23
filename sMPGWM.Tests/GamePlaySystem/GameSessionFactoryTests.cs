using Godot;
using System.Reflection;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.MessageSystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.VfxSystem;
using HeartbeatMonitor = sMPGWM.Scripts.NetworkSystem.HeartbeatMonitor;

namespace sMPGWM.Tests.GamePlaySystem;

[Category("Godot")]
public class GameSessionFactoryTests
{
    [Test]
    public void HostWithoutPreparedAsteroidLayoutFailsExplicitly()
    {
        var cleanupErrors = new List<Exception>();
        var coordinator = new SessionCoordinator(() => { }, _ => Assert.Fail(), cleanupErrors.Add, (_, _) => { });
        coordinator.SessionInitialization.PrepareDefinitions(GameConfig.EnsureCompatibilityData);
        coordinator.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
        using (var scope = new SessionScope(cleanupErrors.Add))
        {
            var error = Assert.Throws<InvalidOperationException>(() => GameSessionFactory.Create(scope, null!, null!, null!,
                new NetworkStartupData(NetworkRole.Host, NetworkType.Lan, 10, 100), coordinator));
            Assert.That(error!.Message, Does.Contain("requires a prepared asteroid layout"));
        }
        Assert.That(cleanupErrors, Is.Empty);
    }

    [TestCase("network")]
    [TestCase("endpoint")]
    public void FailedStartupReleasesBindingsAndAllowsFreshConstruction(string failure)
    {
        var host = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        var parent = new Node();
        var world = new Node2D();
        var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        host.AddChild(parent);
        parent.AddChild(world);
        parent.AddChild(canvas);
        var failures = new List<string>();
        var cleanupErrors = new List<Exception>();
        var coordinator = new SessionCoordinator(() => Assert.Fail("Failed session activated"), failures.Add, cleanupErrors.Add, (_, _) => { });
        GameSession? session = null;
        try
        {
            coordinator.SessionInitialization.PrepareDefinitions(sMPGWM.Scripts.GameConfigSystem.GameConfig.EnsureCompatibilityData);
            coordinator.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
            coordinator.Start(scope =>
            {
                session = GameSessionFactory.Create(scope, parent, canvas, world,
                    new NetworkStartupData(failure == "network" ? (NetworkRole)999 : NetworkRole.Host,
                        NetworkType.Lan, 10, 100, Port: 0) { AsteroidLayout = new AsteroidFieldLayout(0, 1, [], []) }, coordinator);
                AssertUnboundPresentation(session, canvas);
                AssertOnlyTraderStorage(session);
                session.NetworkManager.CreateNetwork();
            });
            Assert.That(failures, Has.Count.EqualTo(1));
            Assert.That(session, Is.Not.Null, string.Join("\n", failures));
            Assert.That(coordinator.State, Is.EqualTo(SessionState.Stopped));
            Assert.That(cleanupErrors, Is.Empty);
            AssertUnboundPresentation(session!, canvas);
            Assert.That(session!.NetworkManager.GameWorld.ItemStore.IsEmpty, Is.True);
            Assert.That(canvas.GetNode<Control>("Root/MenuLayer/ModalBlocker").Visible, Is.False);
            session?.NetworkManager.FailSession("duplicate failure");
            coordinator.Stop();
            Assert.That(failures, Has.Count.EqualTo(1));

            // QueueFree is deferred by production code to permit cleanup during RPC dispatch.
            // Drain those owned nodes synchronously here before constructing another session.
            FreeQueuedChildren(parent);
            Assert.That(NetworkManager.Instance, Is.Null);
            Assert.That(world.GetChildCount(), Is.Zero);
            var fresh = new SessionCoordinator(() => { }, failures.Add, cleanupErrors.Add, (_, _) => { });
            fresh.SessionInitialization.PrepareDefinitions(sMPGWM.Scripts.GameConfigSystem.GameConfig.EnsureCompatibilityData);
            fresh.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
            fresh.Start(scope => session = GameSessionFactory.Create(scope, parent, canvas, world,
                new NetworkStartupData(NetworkRole.Host, NetworkType.Lan, 10, 100) { AsteroidLayout = new AsteroidFieldLayout(0, 1, [], []) }, fresh));
            Assert.That(fresh.State, Is.EqualTo(SessionState.Starting));
            Assert.That(session!.PlayerController.PlayerSession, Is.Null);
            AssertUnboundPresentation(session, canvas);
            AssertOnlyTraderStorage(session);
            fresh.Stop();
            fresh.Stop();
            AssertUnboundPresentation(session, canvas);
            Assert.That(session.NetworkManager.GameWorld.ItemStore.IsEmpty, Is.True);
            FreeQueuedChildren(parent);
            Assert.That(cleanupErrors, Is.Empty);
            Assert.That(failures, Has.Count.EqualTo(1));
            Assert.That(world.GetChildCount(), Is.Zero);
        }
        finally
        {
            coordinator.Stop();
            parent.Free();
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void HostCanStartStopAndStartAgainWithAuthenticationSettingsRestored(bool useSpawningFixture)
    {
        var host = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        var api = (SceneMultiplayer)host.Multiplayer;
        var auth = api.AuthCallback;
        var timeout = api.AuthTimeout;
        var decoding = api.AllowObjectDecoding;
        var previousPeer = api.MultiplayerPeer;
        var failures = new List<string>();
        var cleanupErrors = new List<Exception>();
        var previousFixture = ConfigLoader.Instance.GetValue("general", "use_dev_spawning_fixture");
        try
        {
            ConfigLoader.Instance.SetValue("general", "use_dev_spawning_fixture", useSpawningFixture);
            GameConfig.Load();
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var parent = new Node();
                var world = new Node2D();
                var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
                host.AddChild(parent);
                parent.AddChild(world);
                parent.AddChild(canvas);
                var activations = 0;
                var coordinator = new SessionCoordinator(() =>
                {
                    AssertPreparedInventory(canvas);
                    activations++;
                }, failures.Add, cleanupErrors.Add, (_, _) => { });
                GameSession? session = null;
                int port;
                using (var reservation = new System.Net.Sockets.UdpClient(0))
                    port = ((System.Net.IPEndPoint)reservation.Client.LocalEndPoint!).Port;
                try
                {
                    coordinator.SessionInitialization.PrepareDefinitions(sMPGWM.Scripts.GameConfigSystem.GameConfig.EnsureCompatibilityData);
                    coordinator.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
                    coordinator.Start(scope => session = GameSessionFactory.Create(scope, parent, canvas, world,
                        new NetworkStartupData(NetworkRole.Host, NetworkType.Lan, 10, 1000, Port: port) { AsteroidLayout = new AsteroidFieldLayout(0, 1, [], []) },
                        coordinator));
                    AssertUnboundPresentation(session!, canvas);
                    AssertOnlyTraderStorage(session!);
                    session!.NetworkManager.CreateNetwork();
                    Assert.That(failures, Is.Empty);
                    Assert.That(coordinator.State, Is.EqualTo(SessionState.Active));
                    Assert.That(activations, Is.EqualTo(1));
                    Assert.That(session.PlayerController.PlayerSession?.ControlledShip, Is.Not.Null);
                    Assert.That(session.ItemHotbarController.IsBound, Is.True);
                    Assert.That(CanvasBinding(canvas, "_inventory"), Is.SameAs(session.PlayerController.PlayerSession!.ControlledShip!.InventoryController));
                    Assert.That(CanvasBinding(canvas, "_equipment"), Is.SameAs(session.PlayerController.PlayerSession.ControlledShip.EquipmentController));
                    Assert.That(CanvasBinding(canvas, "_hotbar"), Is.SameAs(session.ItemHotbarController));
                    Assert.That(session.NetworkManager.IsConnected(), Is.True);
                    AssertFixtureShips(session, useSpawningFixture);
                    var synchronization = session.NetworkManager.SynchronizationCoordinator!;
                    AssertCombatWarmupIsIsolated(session, synchronization);
                    for (int step = 1; step <= 60; step++)
                    {
                        synchronization._PhysicsProcess(1.0 / 60);
                        var states = new System.Collections.Generic.List<MovementSample>();
                        Assert.That(MovementWire.ReadBaseline(synchronization.Baseline(), session.NetworkManager.ResolveNetworkEntity, states, out _, out var captured), Is.True);
                        Assert.That(captured, Is.EqualTo(step));
                        Assert.That(states, Has.Count.EqualTo(session.NetworkManager.GameWorld.Entities.Count));
                        Assert.That(states[0].Position, Is.EqualTo(session.PlayerController.PlayerSession!.ControlledShip!.GlobalPosition));
                    }
                    Assert.That(synchronization.CompletedTick, Is.EqualTo(60));
                    AssertFixtureShips(session, useSpawningFixture);
                    coordinator.Stop();
                    synchronization._PhysicsProcess(1.0 / 60);
                    Assert.That(synchronization.CompletedTick, Is.EqualTo(60), "Teardown disables simulation synchronously.");
                    Assert.That(session.PlayerController.PlayerSession, Is.Null);
                    coordinator.Stop();
                    AssertUnboundPresentation(session, canvas);
                    Assert.That(session.NetworkManager.GameWorld.ItemStore.IsEmpty, Is.True);
                    Assert.That(session.NetworkManager.IsConnected(), Is.False);
                    Assert.That(api.AuthCallback, Is.EqualTo(auth));
                    Assert.That(api.AuthTimeout, Is.EqualTo(timeout));
                    Assert.That(api.AllowObjectDecoding, Is.EqualTo(decoding));
                    Assert.That(api.MultiplayerPeer, Is.SameAs(previousPeer));
                    FreeQueuedChildren(parent);
                    Assert.That(NetworkManager.Instance, Is.Null);
                    Assert.That(HeartbeatMonitor.Instance, Is.Null);
                    Assert.That(cleanupErrors, Is.Empty);
                }
                finally
                {
                    coordinator.Stop();
                    parent.Free();
                }
            }
        }
        finally
        {
            ConfigLoader.Instance.SetValue("general", "use_dev_spawning_fixture", previousFixture);
            GameConfig.Load();
        }
    }

    private static void AssertCombatWarmupIsIsolated(GameSession session, SynchronizationCoordinator sync)
    {
        var network = session.NetworkManager;
        var ship = session.PlayerController.PlayerSession!.ControlledShip!;
        var revision = ship.GameplaySyncRevision;
        var cutoff = network.WeaponBaselineCutoff;
        var movement = (byte[])sync.Baseline().Clone();
        var shots = 0;
        network.ShotReceived += (_, _, _) => shots++;
        // Headless startup skips the loading viewport. Exercise preparation with a live session.
        PresentationWarmup.PrepareCombat(host: true);
        Assert.That(shots, Is.Zero);
        Assert.That(network.ShotStagingHighWater, Is.Zero);
        Assert.That(network.ShotBytesPublished, Is.Zero);
        Assert.That(network.WeaponBaselineCutoff, Is.EqualTo(cutoff));
        Assert.That(ship.GameplaySyncRevision, Is.EqualTo(revision));
        Assert.That(sync.Baseline(), Is.EqualTo(movement));
    }

    internal static void AssertPreparedInventory(UiCanvas canvas)
    {
        var manager = canvas.GetNode<UiWindowManager>("Root/MenuLayer/UiContainer/MenuHost");
        var row = manager.GetNode<Control>("WindowScroll/WindowRow");
        Assert.That(row.GetChildCount(), Is.EqualTo(1), "Session activation must follow inventory construction.");
        var menu = row.GetChild<InventoryMenu>(0);
        var cargo = menu.GetNode<InventoryContainer>("%PlayerInventory/%InventoryContainer");
        var equipment = menu.GetNode<EquipmentContainer>("%EquipmentSection/%EquipmentContainer");
        Assert.That(cargo.Cells, Is.Not.Empty);
        Assert.That(equipment.Cells, Is.Not.Empty);
        Assert.That(menu.Visible, Is.False);
        Assert.That(manager.HasBlockingWindow, Is.False);
        Assert.That(manager.InventoryPreparationPending, Is.False);
        foreach (var cell in cargo.Cells) Assert.That(cell.DragRequested, Is.Null);
    }

    private static object? CanvasBinding(UiCanvas canvas, string field) =>
        typeof(UiCanvas).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(canvas);

    private static void AssertOnlyTraderStorage(GameSession session)
    {
        var world = session.NetworkManager.GameWorld;
        Assert.That(world.Players, Is.Empty);
        Assert.That(world.Entities, Is.Empty, "Presentation startup must not spawn ships or allocate their inventories.");
        var containers = (Dictionary<ItemContainerId, ItemContainer>)typeof(ItemStore)
            .GetField("_containers", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(world.ItemStore)!;
        Assert.That(containers.Count, Is.EqualTo(world.Traders.Count), "Only world-owned station inventories exist before gameplay starts.");
        foreach (var trader in world.Traders.Values)
        {
            Assert.That(trader.Inventory.ItemStore, Is.SameAs(world.ItemStore));
            Assert.That(containers[trader.Inventory.ItemContainer.Id], Is.SameAs(trader.Inventory.ItemContainer));
        }
    }

    private static void AssertUnboundPresentation(GameSession session, UiCanvas canvas)
    {
        Assert.That(session.ItemHotbarController.IsBound, Is.False);
        Assert.That(CanvasBinding(canvas, "_inventory"), Is.Null);
        Assert.That(CanvasBinding(canvas, "_equipment"), Is.Null);
        Assert.That(CanvasBinding(canvas, "_transfers"), Is.Null);
        Assert.That(CanvasBinding(canvas, "_hotbar"), Is.Null);
    }

    private static void AssertFixtureShips(GameSession session, bool enabled)
    {
        var world = session.NetworkManager.GameWorld;
        SpaceStationInstance? pirate = null;
        foreach (var station in world.SpaceStations)
        {
            if (station.Definition.HasHubs) continue;
            Assert.That(station.Definition.Id, Is.EqualTo("pirate_station_t1"));
            Assert.That(pirate, Is.Null);
            pirate = station;
            Assert.That(station.PlanetId, Is.EqualTo(world.Universe!.SpawnBodyId));
            Assert.That(station.Position.DistanceTo(world.Universe.SpawnPosition), Is.GreaterThan(1200));
        }
        Assert.That(pirate != null, Is.EqualTo(enabled));
        if (pirate is { Active: false }) world.StepSpaceStations(new SimulationStep(0));
        world.StepAgentSpawners(15);
        world.StepAgentSpawners(15);
        Assert.That(world.Players.Count, Is.EqualTo(1));
        Assert.That(world.Entities.Count, Is.EqualTo(1 + (pirate?.Definition.SpawningDefinition?.MaxSpawned ?? 0)));
        if (pirate == null) return;
        var slots = world.CaptureStationSpawners();
        Assert.That(slots, Has.Length.EqualTo(1));
        for (var i = 0; i < slots.Length; i++)
        {
            var spawner = pirate.Definition.SpawningDefinition!.Spawnings[i];
            var minimum = spawner.MinimumDistance(world.StationAssets!.Get(pirate.DefinitionIndex).Radius);
            Assert.That(slots[i].Entities, Has.Length.EqualTo(spawner.MaxSpawned));
            foreach (var id in slots[i].Entities)
            {
                var ship = world.Entities[id];
                Assert.That(ship.Definition.Id, Is.EqualTo("alien_fighter"));
                Assert.That(ship.ControllingPlayer, Is.Null);
                Assert.That(ship.ShipRuntime.FactionId, Is.EqualTo(2));
                Assert.That(ship.Agent!.CaptureState().Origin.DistanceTo(pirate.Position),
                    Is.InRange(minimum - 1, minimum + spawner.Radius + 1));
                Assert.That(ship.GlobalPosition.IsFinite(), Is.True);
                Assert.That(float.IsFinite(ship.GlobalRotation), Is.True);
                Assert.That(ship.Velocity.IsFinite(), Is.True);
                Assert.That(ship.ShipRuntime.IsEnemy, Is.True);
                Assert.That(ship.ShipRuntime.Energy.Capacity, Is.EqualTo(spawner.Ship.Enemy!.Stats.EnergyStorage));
                Assert.That(ship.GetNode<Sprite2D>("ShipVisuals/Sprite2D").IsVisibleInTree(), Is.True);
            }
        }
    }

    private static void FreeQueuedChildren(Node parent)
    {
        foreach (var child in parent.GetChildren())
        {
            if (child.IsQueuedForDeletion()) child.Free();
            else FreeQueuedChildren(child);
        }
    }

}

