using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.UiSystem;

internal sealed class InventorySessionPreparationBenchmark : IDisposable
{
    private readonly Node _host;
    private readonly Control _parent;
    private readonly Node2D _world;
    private readonly SessionCoordinator _coordinator;
    private readonly List<string> _errors = new();
    private GameSession? _session;
    private bool _disposed;
    private bool _client;
    internal UiCanvas Canvas { get; }
    internal InventoryPreparationFixture Fixture { get; private set; } = null!;
    internal double SeedMs { get; private set; }
    internal double LoadingMs { get; private set; }
    internal double InventoryPreparationMs { get; private set; }
    private long _inventoryPreparationStarted;
    internal int Activations { get; private set; }

    private InventorySessionPreparationBenchmark(Node host)
    {
        _host = host;
        _parent = new Control { Name = "InventorySession", MouseFilter = Control.MouseFilterEnum.Ignore };
        host.AddChild(_parent);
        _parent.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        Canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        _parent.AddChild(Canvas);
        Canvas.InventoryPreparationChanged += PreparationChanged;
        var container = new SubViewportContainer
        {
            Name = "WorldViewPortContainer", Stretch = true, MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _parent.AddChild(container);
        container.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var viewport = new SubViewport
        {
            Name = "WorldViewport", TransparentBg = true, HandleInputLocally = false,
            AudioListenerEnable2D = true, Size = new Vector2I(1280, 720),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        container.AddChild(viewport);
        _world = GD.Load<PackedScene>("res://scenes/game/world_scene.tscn").Instantiate<Node2D>();
        viewport.AddChild(_world);
        _coordinator = new SessionCoordinator(() =>
        {
            Activations++;
            InventoryPreparationFixture.Require(ModalController.Instance.IsLoading, "Loading disappeared before session readiness.");
            InventoryPreparationFixture.Require(_coordinator!.SessionInitialization.Stage == SessionInitializationStage.Ready,
                "Session activated before inventory readiness.");
            InventoryPreparationFixture.Require(!Canvas.HasBlockingWindow, "Preparation registered an interactive window.");
            _session!.PlayerController.SetSessionActive(true);
            _session.MessageController.SetActive(true);
            ModalController.Instance.HideLoadingScreen();
        }, _errors.Add, error => _errors.Add(error.ToString()), (_, _) => { });
    }

    internal static async Task<InventorySessionPreparationBenchmark> StartAsync(Node host, string mode)
    {
        var result = new InventorySessionPreparationBenchmark(host);
        try
        {
            await result.Start(mode);
            return result;
        }
        catch { result.Dispose(); throw; }
    }

    private void PreparationChanged(bool preparing)
    {
        if (preparing) _inventoryPreparationStarted = Stopwatch.GetTimestamp();
        else if (_inventoryPreparationStarted != 0)
        {
            InventoryPreparationMs += Stopwatch.GetElapsedTime(_inventoryPreparationStarted).TotalMilliseconds;
            _inventoryPreparationStarted = 0;
        }
    }

    private async Task Start(string mode)
    {
        _client = mode == "client-session";
        var timer = Stopwatch.StartNew();
        ModalController.Instance.ShowLoadingScreen(() => _coordinator.SessionInitialization.Progress);
        await Frame();
        _coordinator.SessionInitialization.PrepareDefinitions(GameConfig.EnsureCompatibilityData);
        await _coordinator.SessionInitialization.PrepareAsteroidAssets(async (progress, cancellation) =>
        {
            await AsteroidPreparation.PrepareAsync(Frame, progress, cancellation);
        });
        ThrowIfFailed();
        RestoredWorldState? saved = null;
        if (mode == "restored-session") saved = CaptureSeededWorld();
        var port = Port();
        var startup = new NetworkStartupData(_client ? NetworkRole.Client : NetworkRole.Host,
            NetworkType.Lan, 10, 30000, Address: _client ? "127.0.0.1" : "", Port: port)
        {
            RestoredWorldState = saved,
            AsteroidLayout = new AsteroidFieldLayout(0, 1, [], []),
            Population = DevelopmentWorldFixture.Create(true, false, 0)
        };
        _coordinator.Start(scope =>
        {
            _session = GameSessionFactory.Create(scope, _parent, Canvas, _world, startup, _coordinator);
            if (!_client && saved == null)
            {
                _session.NetworkManager.GameWorld.EntitySpawned += SeedShip;
                scope.Defer(() => _session.NetworkManager.GameWorld.EntitySpawned -= SeedShip);
            }
        });
        ThrowIfFailed();
        _session!.NetworkManager.CreateNetwork();
        var deadline = Time.GetTicksMsec() + 120000;
        while (_coordinator.State != SessionState.Active)
        {
            ThrowIfFailed();
            if (Time.GetTicksMsec() >= deadline) throw new TimeoutException("Real inventory session preparation timed out.");
            InventoryPreparationFixture.Require(ModalController.Instance.IsLoading, "Loading must remain visible while session starts.");
            await Frame();
        }
        InventoryPreparationFixture.Require(Activations == 1, "Session must activate exactly once.");
        var ship = _session.PlayerController.PlayerSession!.ControlledShip!;
        var transfers = (InventoryEquipmentTransferService)typeof(UiCanvas)
            .GetField("_transfers", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Canvas)!;
        Fixture = new InventoryPreparationFixture(ship.InventoryController, ship.EquipmentController, transfers, false);
        Fixture.AssertFull();
        LoadingMs = timer.Elapsed.TotalMilliseconds;
    }

    private RestoredWorldState CaptureSeededWorld()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new DevelopmentLoadout() };
        _host.AddChild(world);
        try
        {
            world.InstallUniverse(UniverseGenerator.GenerateDefault());
            world.ApproveSpawn(1, PlayerStartupData.Create());
            SeedShip(world.Players[1].ControlledShip!);
            return world.CaptureState(0, 0);
        }
        finally { world.Clear(); world.Free(); }
    }

    private void SeedShip(ShipController ship)
    {
        var timer = Stopwatch.StartNew();
        var inventory = ship.InventoryController;
        var entries = inventory.InventorySnapshot.Occupied;
        var temporary = inventory.ItemStore.CreateContainer(Math.Max(1, entries.Count));
        try
        {
            for (var index = 0; index < entries.Count; index++)
            {
                var entry = entries[index];
                InventoryPreparationFixture.Require(inventory.ItemStore.TransferItem(entry.Entity.Id,
                    new ItemLocation(inventory.ItemContainer.Id, entry.Address), new ItemLocation(temporary.Id, index),
                    inventory.Revision, temporary.Revision) == TransferResult.Success, "Cannot clear development cargo.");
            }
        }
        finally { inventory.ItemStore.DestroyContainer(temporary); }
        using var transfers = new InventoryEquipmentTransferService(inventory, ship.EquipmentController);
        using var fixture = new InventoryPreparationFixture(inventory, ship.EquipmentController, transfers, true);
        fixture.AssertFull();
        SeedMs += timer.Elapsed.TotalMilliseconds;
    }

    internal async Task ChangeClosedCargoAsync()
    {
        var revision = Fixture.Inventory.Revision;
        if (!_client)
        {
            InventoryPreparationFixture.Require(Fixture.Inventory.ItemStore.CreateItems(Fixture.Inventory.ItemContainer,
                "hydrogen", 1) == InventoryResult.Success, "Authoritative closed cargo change failed.");
            return;
        }
        var command = System.Environment.GetEnvironmentVariable("SMPGWM_BENCHMARK_CHANGE_FILE")
            ?? throw new InvalidOperationException("Missing server command path.");
        File.WriteAllText(command, "add-hydrogen");
        var deadline = Time.GetTicksMsec() + 10000;
        while (Fixture.Inventory.Revision == revision)
        {
            ThrowIfFailed();
            if (Time.GetTicksMsec() >= deadline) throw new TimeoutException("Authoritative cargo change did not replicate.");
            await Frame();
        }
    }

    public static async Task<int> RunServerAsync(Node host, string output)
    {
        try
        {
            using var server = await StartAsync(host, "server");
            var ready = System.Environment.GetEnvironmentVariable("SMPGWM_BENCHMARK_READY_FILE")
                ?? throw new InvalidOperationException("Missing server readiness path.");
            var stop = System.Environment.GetEnvironmentVariable("SMPGWM_BENCHMARK_STOP_FILE")
                ?? throw new InvalidOperationException("Missing server stop path.");
            var change = System.Environment.GetEnvironmentVariable("SMPGWM_BENCHMARK_CHANGE_FILE")
                ?? throw new InvalidOperationException("Missing server command path.");
            File.WriteAllText(ready, "ready");
            var deadline = Time.GetTicksMsec() + 300000;
            while (!File.Exists(stop))
            {
                server.ThrowIfFailed();
                if (Time.GetTicksMsec() >= deadline) throw new TimeoutException("Auxiliary benchmark server timed out.");
                if (File.Exists(change))
                {
                    var applied = false;
                    foreach (var owner in server._session!.NetworkManager.GameWorld.Players.Values)
                    {
                        if (owner.ControllingPeerId == 1 || owner.ControlledShip is not { } ship) continue;
                        InventoryPreparationFixture.Require(ship.InventoryController.ItemStore.CreateItems(
                            ship.InventoryController.ItemContainer, "hydrogen", 1) == InventoryResult.Success,
                            "Server cargo command failed.");
                        applied = true;
                    }
                    if (applied) File.Delete(change);
                }
                await server.Frame();
            }
            File.WriteAllText(output, JsonSerializer.Serialize(new { passed = true, seeded_ms = server.SeedMs }));
            return 0;
        }
        catch (Exception error)
        {
            File.WriteAllText(output, JsonSerializer.Serialize(new { passed = false, error = error.ToString() }));
            LogManager.Error("Scenario failed.", error, channel: "InventorySessionPreparationBenchmark");
            return 1;
        }
    }

    private void ThrowIfFailed()
    {
        if (_errors.Count > 0) throw new InvalidOperationException(string.Join("\n", _errors));
        if (_coordinator.State == SessionState.Stopped) throw new InvalidOperationException("Benchmark session stopped.");
    }

    private async Task Frame() => await _host.ToSignal(_host.GetTree(), SceneTree.SignalName.ProcessFrame);

    private static int Port()
    {
        var configured = System.Environment.GetEnvironmentVariable("SMPGWM_BENCHMARK_PORT");
        if (int.TryParse(configured, out var port)) return port;
        using var reservation = new System.Net.Sockets.UdpClient(0);
        return ((System.Net.IPEndPoint)reservation.Client.LocalEndPoint!).Port;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _coordinator.Stop();
        Canvas.InventoryPreparationChanged -= PreparationChanged;
        if (GodotObject.IsInstanceValid(_parent)) _parent.Free();
        ModalController.Instance.HideLoadingScreen();
    }
}
