using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using Godot;
using System;
using System.Threading;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.MessageSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ParallaxSystem;
using sMPGWM.Scripts.PlayerControllerSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Scripts.GamePlaySystem;

internal static class GameSessionFactory
{
    private static readonly ContextLogger Log = new(nameof(GameSessionFactory));

    public static GameSession Create(SessionScope scope, Node parent, UiCanvas canvas, Node world,
        NetworkStartupData startup, SessionCoordinator coordinator)
    {
        var initialization = coordinator.SessionInitialization;
        if (startup.RestoredWorldState is { } supplied)
        {
            initialization.Report(65, "Saved session: validating universe and player state");
            if (supplied.Universe is { } savedUniverse)
            {
                var current = UniversePreset.LoadDefault();
                if (savedUniverse.Identity != current.Identity || savedUniverse.Resources.Identity != current.Resources.Identity)
                    throw new InvalidOperationException("Restored universe requires matching universe, celestial and resource definitions.");
            }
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
        initialization.Report(65, "Session: preparing abilities and station assets");
        var abilities = scope.Own(new AbilityRuntime(GameplayDefinitions.Current));
        SpaceStationSystem.SpaceStationPreparation.Prepare(GameplayDefinitions.Current.SpaceStations.All);
        var gameWorld = new GameWorld
        {
            Name = nameof(GameWorld), AuthoritativeItems = startup.Role == NetworkRole.Host,
            StationSpawningPaused = true
        };
        scope.Defer(() => ReleaseNode(gameWorld));
        scope.Defer(gameWorld.Clear);
        if (startup.Role == NetworkRole.Host)
        {
            initialization.Report(65, "Universe: preparing celestial regions and resources");
            gameWorld.InstallUniverse(startup.RestoredWorldState?.Universe ?? startup.Universe ?? UniverseGenerator.GenerateDefault());
        }
        if (startup.RestoredWorldState is { } restored)
        {
            initialization.Report(65, "Saved session: restoring ships, items, stations and asteroid state");
            gameWorld.RestoreState(restored);
            abilities.RestoreSequence(restored.AbilitySequence);
        }
        var asteroidAssets = AsteroidPreparation.Current ?? throw new InvalidOperationException("Asteroid assets are not ready.");
        if (startup.Role == NetworkRole.Host)
        {
            initialization.Report(66, "Population: preparing player loadouts");
            gameWorld.InstallPopulation(startup.Population ?? UniversePopulation.AtSpawn(DevelopmentWorldFixture.Create(
                GameConfigSystem.GameConfig.UseDevLoadout, GameConfigSystem.GameConfig.UseDevSpawningFixture,
                0), gameWorld.Universe!.SpawnPosition));
        }
        if (startup.Role == NetworkRole.Host && startup.RestoredWorldState == null)
        {
            initialization.Report(66, "Stations: installing population and trading state");
            if (startup.Stations is { } stations)
            {
                if (!gameWorld.ApplySpaceStations(stations, true)) throw new InvalidOperationException("Invalid prepared station population.");
            }
            else gameWorld.GenerateSpaceStations();
        }
        if (startup.Role == NetworkRole.Host && gameWorld.Asteroids == null)
        {
            initialization.Report(67, "Asteroid fields: installing prepared world layout");
            gameWorld.InstallAsteroids(asteroidAssets, startup.AsteroidLayout ??
                throw new InvalidOperationException("Host startup requires a prepared asteroid layout. Generate the universe asteroid fields before creating the session."));
        }
        initialization.Report(67, "Player: preparing controls, inventory transfers and hotbar");
        var transfers = scope.Own(new InventoryEquipmentTransferService());
        var hotbar = scope.Own(new ItemHotbarController(transfers,
            error => Log.Error("Hotbar observer failed.", error)) { SupportsAbility = id => abilities.GameplayCatalogues.AbilityDefinitions.IsSupported(id, out _) });
        var player = new PlayerController { Name = "PlayerController" };
        scope.Defer(() => ReleaseNode(player));
        scope.Defer(player.Shutdown);
        var messages = scope.Own(new MessageController(error => Log.Error("Message observer failed.", error)));
        scope.Own(new MessagePresentationBinding(messages, canvas, player.PlayerInputPolicy));
        scope.Defer(() =>
        {
            if (GodotObject.IsInstanceValid(canvas))
            {
                canvas.UnbindInventory();
            }
        });
        canvas.UnbindInventory();
        NetworkManager? network = null;
        AbilityTargetingController? targeting = null;
        player.Initialize(canvas, transfers, position => hotbar.Activate(position, _ => { },
            request =>
            {
                if (request.Binding is EquipmentAbilityHotbarBinding binding) targeting?.Begin(binding);
                else if (request.Binding is ToolHotbarBinding tool) network?.ToggleTool(tool.SlotKey);
                else if (request.Binding is ConsumableHotbarBinding consumable) targeting?.Begin(consumable);
                else if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Item hotbar activation has no handler: {request}");
            }), world);
        parent.AddChild(player);
        player.SetSessionActive(false);

        void BindLocalParticipant(PlayerSession? participant)
        {
            if (participant == null) player.UnbindParticipant();
            else player.BindParticipant(participant);
        }
        gameWorld.LocalParticipantChanged += BindLocalParticipant;
        scope.Defer(() => gameWorld.LocalParticipantChanged -= BindLocalParticipant);
        initialization.Report(68, "Universe: preparing background and celestial presentation");
        ParallaxMotion? background = null;
        void ConfigureBackground(UniverseManifest manifest)
        {
            var seed = unchecked((ulong)manifest.Seed);
            if (background?.WorldSeed == seed) return;
            if (background != null)
            {
                gameWorld.RemoveChild(background);
                ReleaseNode(background);
            }
            background = new ParallaxMotion { Name = nameof(ParallaxMotion), WorldSeed = seed };
            gameWorld.AddChild(background);
        }
        gameWorld.UniverseChanged += ConfigureBackground;
        scope.Defer(() => gameWorld.UniverseChanged -= ConfigureBackground);
        if (gameWorld.Universe is { } backgroundUniverse) ConfigureBackground(backgroundUniverse);
        var celestial = new CelestialPresenter { Name = nameof(CelestialPresenter) };
        scope.Defer(() => ReleaseNode(celestial));
        canvas.CelestialPresentation = celestial;
        scope.Defer(() => canvas.CelestialPresentation = null);
        celestial.Failed += coordinator.Fail;
        gameWorld.UniverseChanged += celestial.Configure;
        scope.Defer(() => gameWorld.UniverseChanged -= celestial.Configure);
        if (gameWorld.Universe is { } universe) celestial.Configure(universe);
        gameWorld.AddChild(celestial);
        world.AddChild(gameWorld);
        gameWorld.AddChild(new CelestialDiscoveryUpdater(gameWorld));
        network = new NetworkManager { Name = nameof(NetworkManager), NetworkStartupData = startup, GameWorld = gameWorld, AbilityRuntime = abilities, GameplaySimulation = scope.Own(new GameplaySimulation(gameWorld, abilities)) };
        network.InitializationProgress += step => initialization.Report(70, step);
        var sensors = scope.Own(new SensorSystem.ShipSensorController(gameWorld));
        player.ShipSensorController = sensors;
        network.LocalScanTarget = () => sensors.ScanTarget;
        sensors.SelectionChanged += () => network.UpdateScanTarget(sensors.ScanTarget);
        canvas.BindSensors(sensors, network);
        scope.Defer(() => canvas.BindSensors(null, null));
        player.WeaponSystemsToggleRequested += network.ToggleWeaponSystems;
        network.WeaponFeedback += canvas.ShowGameplayFeedback;
        initialization.Report(68, "Effects: preparing weapons, explosions, tools, drones and kits");
        var effects = new VfxSystem.ShotPresentationController { Name = "WeaponEffects" };
        scope.Defer(() => ReleaseNode(effects));
        world.AddChild(effects);
        effects.Initialize(VfxSystem.VfxAssetProvider.Current);
        scope.Defer(() => effects.Clear(long.MaxValue));
        var explosions = new VfxSystem.ExplosionPresentationController { Name = "ExplosionEffects" };
        scope.Defer(() => ReleaseNode(explosions));
        world.AddChild(explosions);
        explosions.Initialize();
        scope.Own(new VfxSystem.ExplosionPresentationBinding(gameWorld, network, effects, explosions));
        var weaponPresentation = new VfxSystem.WeaponPresentationBinding { Name = "WeaponPresentation" };
        scope.Defer(() => ReleaseNode(weaponPresentation));
        world.AddChild(weaponPresentation);
        weaponPresentation.Initialize(network, effects);
        var shipSounds = new VfxSystem.ShipSoundPresentation { Name = "ShipSounds" };
        scope.Defer(() => ReleaseNode(shipSounds));
        world.AddChild(shipSounds);
        shipSounds.Initialize(network);
        var toolEffects = new VfxSystem.ToolPresentationController { Name = "ToolEffects" };
        scope.Defer(() => ReleaseNode(toolEffects));
        world.AddChild(toolEffects);
        toolEffects.Initialize(VfxSystem.VfxAssetProvider.Current);
        scope.Defer(() => toolEffects.Clear(long.MaxValue, Guid.Empty));
        var toolPresentation = new VfxSystem.ToolPresentationBinding { Name = "ToolPresentation" };
        scope.Defer(() => ReleaseNode(toolPresentation));
        world.AddChild(toolPresentation);
        toolPresentation.Initialize(network, toolEffects);
        var consumableEffects = new VfxSystem.ConsumablePresentationController { Name = "ConsumableEffects" };
        scope.Defer(() => ReleaseNode(consumableEffects));
        world.AddChild(consumableEffects);
        consumableEffects.Initialize(VfxSystem.VfxAssetProvider.Current);
        scope.Defer(() => consumableEffects.Clear(long.MaxValue, Guid.Empty));
        var consumablePresentation = new VfxSystem.ConsumablePresentationBinding { Name = "ConsumablePresentation" };
        scope.Defer(() => ReleaseNode(consumablePresentation));
        world.AddChild(consumablePresentation);
        consumablePresentation.Initialize(network, consumableEffects);
        var purge = new VfxSystem.PurgePresentation { Name = "Purge" };
        scope.Defer(() => ReleaseNode(purge));
        world.AddChild(purge);
        purge.Initialize(network);
        void PresentCast(string ability, ShipSystem.ShipController target, long tick)
        {
            if (ability == "purge") network.StagePurge(target, tick);
        }
        abilities.CastAccepted += PresentCast;
        scope.Defer(() => abilities.CastAccepted -= PresentCast);
        var orbs = new VfxSystem.DisruptiveExplosionPresentation { Name = "DisruptiveExplosion" };
        scope.Defer(() => ReleaseNode(orbs));
        world.AddChild(orbs);
        orbs.Initialize(VfxSystem.VfxAssetProvider.Current);
        orbs.UpdateFrame = () => PresentOrbs(network, orbs);
        void ClearOrbs(long _) => orbs.Clear();
        network.ShotPresentationCleared += ClearOrbs;
        scope.Defer(() => network.ShotPresentationCleared -= ClearOrbs);
        abilities.ConsumableUsed += network.StageConsumableUse;
        scope.Defer(() => abilities.ConsumableUsed -= network.StageConsumableUse);
        network.GameplaySimulation.WeaponSimulation.Session = () => network.SynchronizationCoordinator?.Session ?? Guid.Empty;
        network.GameplaySimulation.WeaponSimulation.EntityIndex = network.GetNetworkEntityIndex;
        network.GameplaySimulation.WeaponSimulation.ResolveEntity = network.ResolveNetworkEntity;
        network.GameplaySimulation.WeaponSimulation.Accepted = network.StageShot;
        network.GameplaySimulation.WeaponSimulation.ProjectileChanged = network.StageProjectile;
        network.VisitProjectiles = network.GameplaySimulation.WeaponSimulation.VisitProjectiles;
#if DEBUG
        network.GameplaySimulation.ToolSimulation.MiningHit = network.LogMiningHit;
#endif
        network.GameplaySimulation.ToolSimulation.Accepted = network.StageToolPulse;
        scope.Defer(() => ReleaseNode(network));
        scope.Defer(network.StopSession);
        var synchronization = new SynchronizationCoordinator
        {
            Name = nameof(SynchronizationCoordinator), PlayerController = player, GameWorld = gameWorld, NetworkManager = network
        };
        scope.Defer(() => ReleaseNode(synchronization));
        scope.Defer(synchronization.Stop);
        initialization.Report(69, "Player: binding targeting, sensors and gameplay interfaces");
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
        network.SynchronizationCoordinator = synchronization;
        parent.AddChild(synchronization);
        var notifications = new SessionNotifications(messages);
        network.Failed += coordinator.Fail;
        var sessionReleased = false;
        scope.Defer(() => sessionReleased = true);
        var asteroidStartupCancellation = scope.Own(new CancellationTokenSource());
        scope.Defer(asteroidStartupCancellation.Cancel);
        network.SessionReady += async () =>
        {
            try
            {
                initialization.Report(70, "Player: applying local loadout, hotbar and weapons");
                bindings.VerifyReady();
                bindings.InitializeAbilitySelection(startup.RestoredWorldState?.LocalHotbar);
                foreach (var ship in gameWorld.Ships) ship.ShipWeaponController.Refresh();
                synchronization.Activate();
                initialization.Report(75, "Asteroid fields: preparing nearby bodies and colliders");
                await gameWorld.PrepareInitialAsteroidCapacityAsync(
                    async () => await parent.ToSignal(parent.GetTree(), SceneTree.SignalName.ProcessFrame),
                    asteroidStartupCancellation.Token);
                if (sessionReleased) return;
                if (DisplayServer.GetName() != "headless")
                {
                    initialization.Report(85, "Universe: preparing celestial textures and map previews");
                    var tree = parent.GetTree();
                    var warmup = VfxSystem.PresentationWarmup.Start(parent, gameWorld.LocalParticipant?.ControlledShip?.ShipPresentation);
                    try
                    {
                        // Draw the effects while the newly bound camera settles.
                        for (var frame = 0; frame < 2; frame++)
                        {
                            await parent.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                            if (sessionReleased) return;
                        }
                    }
                    finally { ReleaseNode(warmup); }
                    // Thumbnail baking is bounded per frame, so allow time proportional to the selected universe.
                    var deadline = Time.GetTicksMsec() + 10000UL + (ulong)(gameWorld.Universe?.Bodies.Length ?? 0) * 100UL;
                    while (!celestial.IsCoverageReady)
                    {
                        if (Time.GetTicksMsec() >= deadline) throw new InvalidOperationException("Initial celestial coverage timed out.");
                        await parent.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                        if (sessionReleased) return;
                    }
                }
                if (sessionReleased) return;
                await initialization.PrepareInventory(cancellation => canvas.PrepareInventoryPresentationAsync(cancellation,
                    step => initialization.Report(95, step)));
                if (sessionReleased || coordinator.SessionInitialization.Stage != SessionInitializationStage.InventoryReady) return;
                coordinator.SessionInitialization.Synchronize(() =>
                {
                    bindings.VerifyReady();
                    gameWorld.StationSpawningPaused = false;
                    // Spawn-time sweeps can finish behind the loading screen.
                    foreach (var ship in gameWorld.Ships)
                        if (ship.ShipRuntime.ShieldProtectionAvailable) ship.ShipPresentation.Shield.SetOnline(true);
                });
            }
            catch (Exception error)
            {
                if (!sessionReleased)
                {
                    Log.Error("Session readiness failed.", error);
                    coordinator.Fail($"Session readiness failed: {error.Message}");
                }
            }
        };
        scope.Own(new PlayerRespawnController(player, network));
        network.MembershipChanged += notifications.MembershipChanged;
        network.LocalJoined += notifications.LocalJoined;
        initialization.Report(69, startup.Role == NetworkRole.Host
            ? "Network: starting host and spawning player"
            : "Network: connecting and synchronizing universe, ships, items, stations and asteroid fields");
        parent.AddChild(network);
        return new GameSession(player, messages, network) { ItemHotbarController = hotbar };
    }

    private static void PresentOrbs(NetworkManager network, VfxSystem.DisruptiveExplosionPresentation effects)
    {
        var world = network.GameWorld;
        if (world.Orbs.Count == 0 || network.SynchronizationCoordinator is not { } sync) return;
        var (local, remote) = sync.EffectPresentationTicks;
        var data = network.AbilityRuntime.GameplayCatalogues;
        var caster = world.LocalParticipant?.ControlledShip?.EntityId;
        foreach (var orb in world.Orbs)
        {
            var tick = orb.CasterId == caster ? local : remote;
            if (tick < orb.LaunchTick || !orb.Active && orb.DetonationTick <= network.WeaponBaselineCutoff) continue;
            var effect = orb.Effect(data);
            var position = orb.PositionAt(tick, effect);
            var baseline = orb.LaunchTick <= network.WeaponBaselineCutoff;
            if (orb.Active || tick < orb.DetonationTick || !baseline && tick - orb.LaunchTick < SimulationTiming.StepsPerSecond)
                effects.UpdateOrb(orb.Id, orb.LaunchPosition, position, tick - orb.LaunchTick, baseline);
            if (!orb.Active && tick >= orb.DetonationTick)
                effects.Detonate(orb.Id, position, (float)data.Targeting.GetById(effect.TargetingId).Radius!.Value,
                    tick - orb.DetonationTick);
        }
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
