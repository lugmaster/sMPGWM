using Godot;
using System.Reflection;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.PlayerControllerSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests.GamePlaySystem;

[Category("Godot")]
public sealed class PlayerRespawnPresentationTests
{
    [Test]
    public void ReplicaWaitsForNewLifeGameplayAndItemsBeforeRestoringView()
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        var parent = new Node();
        root.AddChild(parent);
        var world = new Node2D();
        var host = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        parent.AddChild(world);
        parent.AddChild(host);
        parent.AddChild(canvas);
        var failures = new List<string>();
        var coordinator = new SessionCoordinator(() => { }, failures.Add, e => failures.Add(e.Message), (_, _) => { });
        GameSession? session = null;
        PlayerRespawnController? presentation = null;
        try
        {
            coordinator.SessionInitialization.PrepareDefinitions(GameConfig.EnsureCompatibilityData);
            coordinator.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
            coordinator.Start(scope => session = GameSessionFactory.Create(scope, parent, canvas, world,
                new NetworkStartupData(NetworkRole.Client, NetworkType.Lan, 10, 1000), coordinator));
            host.ApproveSpawn(1, new("fighter"));
            var owner = host.Players[1];
            var client = session!.NetworkManager.GameWorld;
            client.BindLocalPeer(1);
            client.ApplyTopology(host.CaptureTopology());
            using (var items = ItemSnapshotCodec.Encode(owner))
                Assert.That(ItemSnapshotCodec.Apply(items, client.Players[1]), Is.True);
            SetItemBaseline(session.NetworkManager);
            var state = new ShipGameplaySyncState();
            owner.ControlledShip!.CaptureGameplaySyncState(state);
            Assert.That(client.Players[1].ControlledShip!.ApplyGameplaySyncState(state), Is.True);
            presentation = new PlayerRespawnController(session.PlayerController, session.NetworkManager);
            typeof(PlayerRespawnController).GetMethod("Activate", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(presentation, null);
            session.PlayerController.SetSessionActive(true);
            owner.ControlledShip.ShipRuntime.SetHealthCurrent(0);
            owner.ControlledShip.CaptureGameplaySyncState(state);
            Assert.That(client.Players[1].ControlledShip!.ApplyGameplaySyncState(state), Is.True);
            var camera = client.Players[1].ControlledShip!.GetNode<Camera2D>("LocalCamera");
            Assert.That(camera.Enabled, Is.True);
            host.RequestRespawn(1, owner.ControlledShip.EntityId, owner.ControlGeneration);
            host.StepPlayerRespawns(1, _ => true);
            client.ApplyTopology(host.CaptureTopology());
            Assert.That(camera.Enabled, Is.False);
            using (var items = ItemSnapshotCodec.Encode(owner))
                Assert.That(ItemSnapshotCodec.Apply(items, client.Players[1]), Is.True);
            SetItemBaseline(session.NetworkManager);
            Assert.That(camera.Enabled, Is.False, "Item readiness must not expose an uninitialized gameplay replica.");
            owner.ControlledShip.CaptureGameplaySyncState(state);
            Assert.That(client.Players[1].ControlledShip!.ApplyGameplaySyncState(state), Is.True);
            Assert.That(camera.Enabled, Is.True);
            Assert.That(session.PlayerController.PlayerInputPolicy.CanControlPlayer, Is.True);
            Assert.That(session.ItemHotbarController.IsBound, Is.True);
            Assert.That(failures, Is.Empty);
        }
        finally { presentation?.Dispose(); coordinator.Stop(); parent.Free(); }
    }

    private static void SetItemBaseline(NetworkManager network)
    {
        typeof(NetworkManager).GetField("_hasItemBaseline", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(network, true);
        var changed = (Action?)typeof(NetworkManager).GetField("ItemBindingChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(network);
        changed?.Invoke();
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DeathAlertAndRespawnSuspendViewOnlyDuringTransition(bool automatic)
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        var parent = new Node();
        root.AddChild(parent);
        var world = new Node2D();
        var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        var modals = ModalController.Instance;
        parent.AddChild(world);
        parent.AddChild(canvas);
        var viewport = world.GetViewport();
        var audio2D = viewport.AudioListenerEnable2D;
        var audio3D = viewport.AudioListenerEnable3D;
        viewport.AudioListenerEnable2D = viewport.AudioListenerEnable3D = true;
        var errors = new List<Exception>();
        var failures = new List<string>();
        var coordinator = new SessionCoordinator(() => { }, failures.Add, errors.Add, (_, _) => { });
        GameSession? session = null;
        try
        {
            int port;
            using (var reservation = new System.Net.Sockets.UdpClient(0))
                port = ((System.Net.IPEndPoint)reservation.Client.LocalEndPoint!).Port;
            coordinator.SessionInitialization.PrepareDefinitions(GameConfig.EnsureCompatibilityData);
            coordinator.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
            coordinator.Start(scope => session = GameSessionFactory.Create(scope, parent, canvas, world,
                new NetworkStartupData(NetworkRole.Host, NetworkType.Lan, 10, 1000, Port: port)
                {
                    Population = DevelopmentWorldFixture.Create(developmentLoadout: false, includePirateStation: false, 0),
                    AsteroidLayout = new AsteroidFieldLayout(0, 1, [], [])
                }, coordinator));
            session!.NetworkManager.CreateNetwork();
            Assert.That(failures, Is.Empty);
            session.PlayerController.SetSessionActive(true);
            var owner = session.PlayerController.PlayerSession!;
            var ship = owner.ControlledShip!;
            var camera = ship.GetNode<Camera2D>("LocalCamera");
            var transfers = (InventoryEquipmentTransferService)typeof(UiCanvas)
                .GetField("_transfers", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(canvas)!;
            var edit = transfers.OpenEditSession();
            session.ItemHotbarController.SetEditSession(edit);
            var generator = ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("shield_generator")]!;
            Assert.That(session.ItemHotbarController.Assign(new(edit, session.ItemHotbarController.Revision, 0,
                ItemCellAddress.Equipment("shield_generator"), generator.Id, ship.InventoryController.Revision,
                ship.EquipmentController.Revision)), Is.EqualTo(HotbarResult.Success));
            var selected = ship.AbilitySelection.Entries;
            Assert.That(selected, Has.Count.EqualTo(1));
            var bindings = session.ItemHotbarController.Entries;
            ship.ShipRuntime.SetHealthCurrent(0);
            Assert.That(ship.AbilitySelection.Entries, Is.SameAs(selected));
            Assert.That(session.ItemHotbarController.Resolve(0).Available, Is.False);
            var alert = FindAlert(modals);
            Assert.That(alert, Is.Not.Null);
            Assert.That(alert!.GetNode<Button>("%ContentContainer/OkButton").Text, Is.EqualTo("Respawn"));
            Assert.That(alert.GetNode<Button>("%CloseButton").Visible, Is.False);
            Assert.That(session.PlayerController.PlayerInputPolicy.CanControlPlayer, Is.False);
            Assert.That(camera.Enabled, Is.True);
            Assert.That(viewport.AudioListenerEnable2D, Is.True);
            Assert.That(viewport.AudioListenerEnable3D, Is.True);
            var suspended = false;
            owner.Respawning += () => suspended = !camera.Enabled && !viewport.AudioListenerEnable2D && !viewport.AudioListenerEnable3D;
            if (automatic)
            {
                session.NetworkManager.GameWorld.StepPlayerRespawns(1, _ => true);
                session.NetworkManager.GameWorld.StepPlayerRespawns(owner.RespawnDeadlineTick, _ => true);
            }
            else
            {
                alert.GetNode<Button>("%ContentContainer/OkButton").EmitSignal(Button.SignalName.Pressed);
                Assert.That(camera.Enabled, Is.False);
                Assert.That(viewport.AudioListenerEnable2D, Is.False);
                Assert.That(viewport.AudioListenerEnable3D, Is.False);
                session.NetworkManager.SynchronizationCoordinator!._PhysicsProcess(1d / 60);
            }
            Assert.That(suspended, Is.True);
            Assert.That(alert.Visible, Is.False);
            Assert.That(ship.ShipRuntime.IsAlive, Is.True);
            Assert.That(camera.Enabled, Is.True);
            Assert.That(viewport.AudioListenerEnable2D, Is.True);
            Assert.That(viewport.AudioListenerEnable3D, Is.True);
            Assert.That(session.PlayerController.PlayerInputPolicy.CanControlPlayer, Is.True);
            Assert.That(session.ItemHotbarController.IsBound, Is.True);
            Assert.That(session.ItemHotbarController.Entries, Is.SameAs(bindings));
            Assert.That(ship.AbilitySelection.Entries, Is.SameAs(selected));
            Assert.That(session.ItemHotbarController.Resolve(0).Available, Is.True);
            var tick = ship.ShipRuntime.AuthoritativeTick;
            for (var step = 0; step < 240; step++) ship.ShipRuntime.AdvanceResources(++tick);
            ship.ShipRuntime.SetShieldCurrent(10);
            Assert.That(ship.RequestAbility(session.NetworkManager.AbilityRuntime, "shieldRecharge",
                AbilitySource.Equipment("shield_generator", checked((long)generator.Id.Value)), ship,
                tick + 1), Is.EqualTo(AbilityActivationResult.Accepted));
            Assert.That(ship.ShipRuntime.Shield.Current, Is.GreaterThan(10));

            ship.ShipRuntime.SetHealthCurrent(0);
            var secondAlert = FindAlert(modals)!;
            Assert.That(secondAlert, Is.Not.Null);
            coordinator.Stop();
            Assert.That(secondAlert.Visible, Is.False);
            Assert.That(errors, Is.Empty);
            Assert.That(failures, Is.Empty);
        }
        finally
        {
            coordinator.Stop();
            viewport.AudioListenerEnable2D = audio2D;
            viewport.AudioListenerEnable3D = audio3D;
            parent.Free();
        }
    }

    private static AlertModal? FindAlert(Node modals)
    {
        foreach (var layer in modals.GetChildren())
            foreach (var node in layer.GetChildren())
                if (node is AlertModal { Visible: true } alert && !alert.IsQueuedForDeletion()) return alert;
        return null;
    }
}
