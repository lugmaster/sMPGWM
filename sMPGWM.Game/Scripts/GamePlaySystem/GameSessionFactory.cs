using Godot;
using System;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.MessageSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ParallaxSystem;
using sMPGWM.Scripts.PlayerControllerSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.WorldSystem;
using Logger = sMPGWM.Scripts.LoggingSystem.Logger;

namespace sMPGWM.Scripts.GamePlaySystem;

internal static class GameSessionFactory
{
    public static GameSession Create(SessionScope scope, Node parent, UiCanvas canvas, Node world,
        NetworkStartupData startup, SessionCoordinator coordinator)
    {
        if (startup.RestoredWorld is { } supplied)
        {
            if (startup.Role != NetworkRole.Host || supplied.Players.Count > startup.MaxPlayers)
                throw new InvalidOperationException("Restored state requires a host with sufficient player capacity.");
            var hasHost = false;
            foreach (var owner in supplied.Players)
            {
                if (owner?.Binding == null || owner.Binding.Peer != 1)
                    throw new InvalidOperationException("Restored network startup requires host-only participant bindings; remote peers need authenticated reconnect mapping.");
                if (owner.Binding.Entity != "") hasHost = true;
            }
            if (!hasHost) throw new InvalidOperationException("Restored startup requires the host's controlled ship.");
        }
        var abilities = scope.Own(new AbilityRuntime(GameplayDefinitions.Current));
        var participants = new GameWorld
        {
            Name = nameof(GameWorld), AuthoritativeItems = startup.Role == NetworkRole.Host,
            Loadout = GameConfigSystem.GameConfig.UseDevLoadout ? new DevelopmentLoadout() : new StartLoadout()
        };
        scope.Defer(() => ReleaseNode(participants));
        scope.Defer(participants.Clear);
        if (startup.RestoredWorld is { } restored)
        {
            participants.RestoreState(restored);
            abilities.RestoreSequence(restored.AbilitySequence);
        }
        var transfers = scope.Own(new InventoryEquipmentTransferService());
        var hotbar = scope.Own(new ItemHotbarController(transfers,
            error => Logger.Error($"Hotbar observer failed: {error}")) { SupportsAbility = id => abilities.Definitions.Abilities.IsSupported(id, out _) });
        var player = new PlayerController { Name = "PlayerController" };
        scope.Defer(() => ReleaseNode(player));
        scope.Defer(player.Shutdown);
        var messages = scope.Own(new MessageController(error => Logger.Error($"Message observer failed: {error}")));
        scope.Own(new MessagePresentationBinding(messages, canvas, player.InputPolicy));
        scope.Defer(() =>
        {
            if (GodotObject.IsInstanceValid(canvas))
            {
                canvas.UnbindInventory();
            }
        });
        canvas.UnbindInventory();
        AbilityTargetingController? targeting = null;
        player.Initialize(canvas, transfers, position => hotbar.Activate(position, _ => { },
            request =>
            {
                if (request.Binding is EquipmentAbilityHotbarBinding binding) targeting?.Begin(binding);
                else if (request.Binding is ConsumableHotbarBinding consumable) targeting?.Begin(consumable);
                else Logger.Info($"Item hotbar activation requested: {request}");
            }), world);
        parent.AddChild(player);
        player.SetSessionActive(false);

        participants.LocalPlayer = player;
        participants.AddChild(new ParallaxMotion { Name = nameof(ParallaxMotion) });
        world.AddChild(participants);
        var network = new NetworkManager { Name = nameof(NetworkManager), Startup = startup, World = participants, Abilities = abilities, Simulation = scope.Own(new GameplaySimulation(participants, abilities)) };
        var sensors = scope.Own(new SensorSystem.ShipSensorController(participants));
        player.Sensors = sensors;
        sensors.Changed += () => network.UpdateScanTarget(sensors.ScanTarget);
        canvas.BindSensors(sensors, network);
        scope.Defer(() => canvas.BindSensors(null, null));
        player.ReloadRequested += network.ReloadWeapons;
        var effects = new VfxSystem.ShotPresentationController { Name = "WeaponEffects" };
        scope.Defer(() => ReleaseNode(effects));
        world.AddChild(effects);
        effects.Initialize();
        scope.Defer(() => effects.Clear(long.MaxValue));
        var weaponPresentation = new VfxSystem.WeaponPresentationBinding { Name = "WeaponPresentation" };
        scope.Defer(() => ReleaseNode(weaponPresentation));
        world.AddChild(weaponPresentation);
        weaponPresentation.Initialize(network, effects);
        network.Simulation.Weapons.Session = () => network.Synchronization?.Session ?? Guid.Empty;
        network.Simulation.Weapons.EntityIndex = network.GetWeaponEntityIndex;
        network.Simulation.Weapons.Accepted = network.StageShot;
        scope.Defer(() => ReleaseNode(network));
        scope.Defer(network.StopSession);
        var synchronization = new SynchronizationCoordinator
        {
            Name = nameof(SynchronizationCoordinator), Player = player, World = participants, Network = network
        };
        scope.Defer(() => ReleaseNode(synchronization));
        scope.Defer(synchronization.Stop);
        transfers.SetAuthority(network.RequestItemTransfer);
        targeting = new AbilityTargetingController(network, player, canvas) { Name = "AbilityTargeting" };
        world.AddChild(targeting);
        var bindings = scope.Own(new LocalPlayerBindings(player, network, canvas, transfers, hotbar, targeting));
        canvas.CancelGameplayAction = () =>
        {
            if (!targeting.IsTargeting) return false;
            targeting.Cancel();
            return true;
        };
        scope.Defer(() => canvas.CancelGameplayAction = null);
        scope.Defer(() => ReleaseNode(targeting));
        scope.Defer(targeting.Cancel);
        network.AbilityFeedback += result => canvas.ShowGameplayFeedback(AbilityActivationResultText.Format(result));
        network.ItemFeedback += canvas.ShowGameplayFeedback;
        canvas.BindGameplay(network);
        scope.Defer(() => canvas.BindGameplay(null));
        network.Synchronization = synchronization;
        parent.AddChild(synchronization);
        var notifications = new SessionNotifications(messages);
        network.Failed += coordinator.Fail;
        network.SessionReady += () => coordinator.Initialization.Synchronize(() =>
        {
            if (startup.Role == NetworkRole.Host && startup.RestoredWorld == null && GameConfigSystem.GameConfig.UseDevSpawningFixture)
                participants.Spawning.Request = new HostileSpawnRequest("alien_fighter", new Vector2(640, 200), 0, 2,
                    new AlienFighterLoadout()) { SquadId = 1 };
            bindings.VerifyReady();
            bindings.InitializeAbilitySelection(startup.RestoredWorld?.LocalHotbar);
            foreach (var ship in participants.Ships) ship.Weapons.Refresh();
            synchronization.Activate();
        });
        scope.Own(new PlayerRespawnController(player, network));
        network.MembershipChanged += notifications.MembershipChanged;
        network.LocalJoined += notifications.LocalJoined;
        parent.AddChild(network);
        return new GameSession(player, messages, network) { Hotbar = hotbar };
    }

    private static void ReleaseNode(Node node)
    {
        if (!GodotObject.IsInstanceValid(node)) return;
        node.ProcessMode = Node.ProcessModeEnum.Disabled;
        // May be called from an RPC or signal on this node. Free after its callback returns.
        if (node.IsInsideTree()) node.QueueFree();
        else node.Free();
    }
}
