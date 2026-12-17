using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.GamePlaySystem;

[Category("Godot")]
public class RestoredSessionTests
{
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void HostRestartsFromSuppliedStateWithoutFreshSpawnOrClockReset(bool emptyHotbar, bool withoutHotbar)
    {
        Guid oldSession = default;
        RestartHost(Capture, Verify);

        RestoredWorldState Capture(GameSession session)
        {
            var synchronization = session.NetworkManager.SynchronizationCoordinator!;
            var ship = session.PlayerController.PlayerSession!.ControlledShip!;
            Assert.That(session.ItemHotbarController.CaptureAbilitySelection(), Is.Empty);
            Assert.That(ship.AbilitySelection.Entries, Is.Empty);
            var bindings = new HotbarBinding?[ItemHotbarState.PositionCount];
            bindings[0] = new EquipmentAbilityHotbarBinding("shield_generator", "shieldCapacityBoost");
            bindings[1] = bindings[0];
            session.ItemHotbarController.RestoreState(new ItemHotbarSnapshot(0, bindings));
            Assert.That(ship.AbilitySelection.Entries, Is.EqualTo(new[]
            {
                new AbilitySelectionEntry("shieldCapacityBoost", AbilitySourceKind.Equipment, "shield_generator")
            }));
            session.ItemHotbarController.SetEditSession(123);
            Assert.That(session.ItemHotbarController.Clear(123, session.ItemHotbarController.Revision, 0), Is.EqualTo(HotbarResult.Success));
            Assert.That(ship.AbilitySelection.Entries, Has.Count.EqualTo(1));
            Assert.That(session.ItemHotbarController.Move(123, session.ItemHotbarController.Revision, 1, 4), Is.EqualTo(HotbarResult.Success));
            Assert.That(ship.AbilitySelection.Entries, Has.Count.EqualTo(1));
            if (emptyHotbar)
            {
                Assert.That(session.ItemHotbarController.Clear(123, session.ItemHotbarController.Revision, 4), Is.EqualTo(HotbarResult.Success));
                Assert.That(ship.AbilitySelection.Entries, Is.Empty);
            }
            for (var tick = 0; tick < 60; tick++) synchronization._PhysicsProcess(1.0 / 60);
            ship.ShipRuntime.SetShieldCurrent(17);
            oldSession = synchronization.Session;
            var saved = session.CaptureState();
            return withoutHotbar
                ? new RestoredWorldState(saved.CompletedTick, saved.AbilitySequence, saved.NextSpawnIndex, saved.Ships, saved.Players)
                : saved;
        }

        void Verify(GameSession session, RestoredWorldState saved)
        {
            var synchronization = session.NetworkManager.SynchronizationCoordinator!;
            var owner = session.PlayerController.PlayerSession!;
            var ship = owner.ControlledShip!;
            Assert.That(synchronization.Session, Is.Not.EqualTo(oldSession));
            Assert.That(synchronization.CompletedTick, Is.EqualTo(60));
            Assert.That(session.NetworkManager.GameplaySimulation.CompletedTick, Is.EqualTo(60));
            Assert.That(ship.EntityId, Is.EqualTo(saved.Ships[0].Entity.EntityId));
            Assert.That(owner.ControlGeneration, Is.EqualTo(saved.Players[0].Binding.Generation));
            Assert.That(owner.InventoryController!.ItemContainer.Id, Is.EqualTo(saved.Ships[0].Inventory!.Id));
            Assert.That(ship.EquipmentController.ItemContainer.Id, Is.EqualTo(saved.Ships[0].Equipment!.Id));
            Assert.That(ship.EquipmentController.Revision, Is.EqualTo(saved.Ships[0].Equipment!.Revision));
            Assert.That(ship.ShipRuntime.Shield.Current, Is.EqualTo(17));
            Assert.That(ship.ShipRuntime.Energy.Current, Is.EqualTo(saved.Ships[0].Runtime.EnergyCurrent));
            if (withoutHotbar)
            {
                Assert.That(session.ItemHotbarController.Revision, Is.Zero);
                Assert.That(session.ItemHotbarController.Entries[0], Is.EqualTo(
                    new EquipmentAbilityHotbarBinding("shield_generator", "shieldCapacityBoost")));
            }
            else
            {
                Assert.That(session.ItemHotbarController.Revision, Is.EqualTo(saved.LocalHotbar!.Revision));
                Assert.That(session.ItemHotbarController.Entries, Is.EqualTo(saved.LocalHotbar.Entries));
            }
            Assert.That(ship.AbilitySelection.Entries.Count, Is.EqualTo(emptyHotbar ? 0 : 1));
            var restoredBindings = session.ItemHotbarController.Entries;
            session.ItemHotbarController.InitializeEquipmentAbilities();
            Assert.That(session.ItemHotbarController.Entries, Is.SameAs(restoredBindings));
            synchronization._PhysicsProcess(1.0 / 60);
            Assert.That(synchronization.CompletedTick, Is.EqualTo(61));
            Assert.That(ship.ShipRuntime.AuthoritativeTick, Is.EqualTo(61));
            Assert.That(session.NetworkManager.GameWorld.Entities.Count, Is.EqualTo(saved.Ships.Count));
        }
    }

    [Test]
    public void RestoredHostKeepsSpentRoundsAndDiscardsHeldControlsAndQueuedReload()
    {
        RestartHost(Capture, Verify);

        static RestoredWorldState Capture(GameSession session)
        {
            var network = session.NetworkManager;
            var synchronization = network.SynchronizationCoordinator!;
            synchronization._PhysicsProcess(SimulationTiming.DeltaSeconds);
            var ship = session.PlayerController.PlayerSession!.ControlledShip!;
            var equipment = ship.EquipmentController;
            var item = equipment.EquipmentSnapshot.Slots[equipment.FindSlot("weapon_1")]!;
            var weapon = (WeaponItemDefinition)item.ItemDefinition;
            Assert.That(item.WeaponRuntimeState!.TryAccept(synchronization.CompletedTick, weapon.AttackSpeed, true), Is.True);
            ship.SetInput(new(Vector2.Right, 0.5f, true, true, false, false, 1, equipment.Revision));
            Assert.That(ship.ShipInputState.FireMask, Is.EqualTo(1));
            network.ReloadWeapons();
            Assert.That(network.GameplaySimulation.WeaponSimulation.ReloadCommandProcessor.Count, Is.EqualTo(1));
            return session.CaptureState();
        }

        static void Verify(GameSession session, RestoredWorldState saved)
        {
            var network = session.NetworkManager;
            var ship = session.PlayerController.PlayerSession!.ControlledShip!;
            var equipment = ship.EquipmentController;
            var state = equipment.EquipmentSnapshot.Slots[equipment.FindSlot("weapon_1")]!.WeaponRuntimeState!;
            Assert.That(ship.ShipInputState.Direction, Is.EqualTo(Vector2.Zero));
            Assert.That(ship.ShipInputState.HasAim, Is.False);
            Assert.That(ship.ShipInputState.Afterburner, Is.False);
            Assert.That(ship.ShipInputState.FireMask, Is.Zero);
            Assert.That(network.GameplaySimulation.WeaponSimulation.ReloadCommandProcessor.Count, Is.Zero);
            network.SynchronizationCoordinator!._PhysicsProcess(SimulationTiming.DeltaSeconds);
            Assert.That(network.GameplaySimulation.CompletedTick, Is.EqualTo(saved.CompletedTick + 1));
            Assert.That(state.IsReloading, Is.False);
            Assert.That(state.Rounds, Is.EqualTo(state.Capacity - 1));
        }
    }

    private static void RestartHost(Func<GameSession, RestoredWorldState> capture, Action<GameSession, RestoredWorldState> verify)
    {
        var host = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        RestoredWorldState? saved = null;
        var errors = new List<string>();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var parent = new Node();
            var world = new Node2D();
            var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
            host.AddChild(parent);
            parent.AddChild(world);
            parent.AddChild(canvas);
            var coordinator = new SessionCoordinator(() => GameSessionFactoryTests.AssertPreparedInventory(canvas),
                errors.Add, error => errors.Add(error.Message), (_, _) => { });
            GameSession? session = null;
            int port;
            using (var reservation = new System.Net.Sockets.UdpClient(0))
                port = ((System.Net.IPEndPoint)reservation.Client.LocalEndPoint!).Port;
            try
            {
                coordinator.SessionInitialization.PrepareDefinitions(GameConfig.EnsureCompatibilityData);
                coordinator.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
                coordinator.Start(scope => session = GameSessionFactory.Create(scope, parent, canvas, world,
                    new NetworkStartupData(NetworkRole.Host, NetworkType.Lan, 10, 1000, Port: port)
                    {
                        RestoredWorldState = saved,
                        AsteroidLayout = new AsteroidFieldLayout(0, 1, [], [])
                    },
                    coordinator));
                session!.NetworkManager.CreateNetwork();
                Assert.That(errors, Is.Empty);
                Assert.That(coordinator.State, Is.EqualTo(SessionState.Active));
                if (saved == null) saved = capture(session);
                else verify(session, saved);
            }
            finally
            {
                coordinator.Stop();
                parent.Free();
            }
        }
        Assert.That(errors, Is.Empty);
    }

    [Test]
    public void SavedRemotePeerBindingsCannotClaimNewTransportPeers()
    {
        var failures = new List<string>();
        var coordinator = new SessionCoordinator(() => Assert.Fail("Invalid restore activated"), failures.Add, _ => Assert.Fail(), (_, _) => { });
        var saved = new RestoredWorldState(0, 0, 0, Array.Empty<RestoredShipState>(),
            new[] { new RestoredPlayerState(new ParticipantBinding(2, 0, "")) });
        coordinator.SessionInitialization.PrepareDefinitions(() => { });
        coordinator.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
        coordinator.Start(scope => GameSessionFactory.Create(scope, null!, null!, null!,
            new NetworkStartupData(NetworkRole.Host, NetworkType.Lan, 10, 1000)
            {
                RestoredWorldState = saved,
                AsteroidLayout = new AsteroidFieldLayout(0, 1, [], [])
            },
            coordinator));
        Assert.That(coordinator.State, Is.EqualTo(SessionState.Stopped));
        Assert.That(failures, Has.Count.EqualTo(1));
        Assert.That(failures[0], Does.Contain("authenticated reconnect mapping"));
    }

    [TestCase("item")]
    [TestCase("slot")]
    [TestCase("ability")]
    public void InvalidHotbarReferenceDoesNotInstallAndCanRetry(string invalid)
    {
        var store = new sMPGWM.Scripts.ItemSystem.ItemStore();
        using var inventory = new sMPGWM.Scripts.InventorySystem.InventoryController(store);
        using var equipment = new sMPGWM.Scripts.EquipmentSystem.EquipmentController(store);
        using var transfers = new sMPGWM.Scripts.EquipmentSystem.InventoryEquipmentTransferService(inventory, equipment);
        using var hotbar = new ItemHotbarController(inventory, equipment, transfers);
        var entries = new HotbarBinding?[ItemHotbarState.PositionCount];
        entries[0] = invalid switch
        {
            "item" => new ConsumableHotbarBinding("missing_item"),
            "slot" => new WeaponHotbarBinding("missing_slot"),
            _ => new EquipmentAbilityHotbarBinding("shield_generator", "missing_ability")
        };
        Assert.Throws<ArgumentException>(() => hotbar.RestoreState(new ItemHotbarSnapshot(4, entries)));
        Assert.That(hotbar.Revision, Is.Zero);
        Assert.That(hotbar.Entries[0], Is.Null);
        hotbar.RestoreState(new ItemHotbarSnapshot(0, new HotbarBinding?[ItemHotbarState.PositionCount]));
        hotbar.InitializeEquipmentAbilities();
        Assert.That(hotbar.Revision, Is.Zero);
    }
}
