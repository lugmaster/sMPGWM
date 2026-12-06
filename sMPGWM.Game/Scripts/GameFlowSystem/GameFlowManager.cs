using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.AsteroidSystem;
using System;
using System.Threading.Tasks;
using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.SteamSystem;
using sMPGWM.Scripts.UtilitySystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using Logger = sMPGWM.Scripts.LoggingSystem.Logger;
using ModalController = sMPGWM.Scripts.UtilitySystem.UiComponents.ModalController;

namespace sMPGWM.Scripts.GameFlowSystem;

public partial class GameFlowManager : AbstractSingleton<GameFlowManager>
{
    private GameFlowState _gameFlowState = GameFlowState.StartMenu;
    private NetworkStartupData? _pendingStartupData;
    private long _navigationGeneration;
    internal SessionCoordinator? SessionCoordinator { get; private set; }

    public NetworkStartupData? ConsumeNetworkStartup()
    {
        var startup = _pendingStartupData;
        _pendingStartupData = null;
        return startup;
    }

    public void StartNetworkGame(NetworkStartupData startupData)
    {
        if (_gameFlowState != GameFlowState.StartMenu) return;
        SessionCoordinator = new SessionCoordinator(CompleteLoading, PresentSessionFailure,
            error => Logger.Error($"Session cleanup failed: {error}"));
        _pendingStartupData = startupData;
        BeginSessionLoading();
    }

    private async void BeginSessionLoading()
    {
        var generation = ++_navigationGeneration;
        var session = SessionCoordinator!;
        SetState(GameFlowState.Loading);
        // Headless servers have no rendered frames to await.
        if (DisplayServer.GetName() == "headless")
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        else
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (!IsInsideTree() || generation != _navigationGeneration || session.State == SessionState.Stopped) return;
        session.SessionInitialization.PrepareDefinitions(() =>
        {
            GameConfig.EnsureCompatibilityData();
            foreach (var catalogue in GameplayDataSystem.GameplayDefinitions.PreparedCatalogues)
                session.SessionInitialization.Report(5, $"Catalogue ready: {catalogue}", "Loaded at application startup");
            session.SessionInitialization.Report(8, "Ship, station and visual-effect assets ready", "Prepared at application startup");
        });
        if (session.State == SessionState.Stopped) return;
        await session.SessionInitialization.PrepareAsteroidAssets(async (_, cancellation) =>
        {
            async Task YieldFrame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var appearancePercent = 10;
            var assets = await AsteroidPreparation.PrepareAsync(YieldFrame,
                (completed, total) => appearancePercent = 10 + (total == 0 ? 0 : 20 * completed / total), cancellation,
                (step, detail) => session.SessionInitialization.Report(appearancePercent, step, detail));
            if (_pendingStartupData is { RestoredWorldState: null, Role: NetworkRole.Host } startup)
            {
                await YieldFrame();
                cancellation.ThrowIfCancellationRequested();
                var universe = startup.Universe ?? UniverseGenerator.GenerateDefault(step => session.SessionInitialization.Report(32, step));
                if (startup.Universe != null)
                    session.SessionInitialization.Report(32, "Universe: using the generated setup preview", $"{universe.Systems.Length} systems, {universe.Bodies.Length} celestial bodies");
                session.SessionInitialization.Report(34, "Population: preparing player and agent loadouts");
                await YieldFrame();
                cancellation.ThrowIfCancellationRequested();
                var population = startup.Population ?? DevelopmentWorldFixture.Create(GameConfig.UseDevLoadout,
                    GameConfig.UseDevSpawningFixture, unchecked((ulong)universe.Seed));
                if (startup.Population == null) population = UniversePopulation.AtSpawn(population, universe.SpawnPosition);
                session.SessionInitialization.Report(36, "Stations: preparing assets and generating station population");
                await YieldFrame();
                cancellation.ThrowIfCancellationRequested();
                SpaceStationSystem.SpaceStationPreparation.Prepare(GameplayDataSystem.GameplayDefinitions.Current.SpaceStations.All);
                var stations = WorldStationPopulation.Generate(universe, population);
                session.SessionInitialization.Report(38, "Asteroid fields: reserving clearance around stations and spawn points");
                var reservations = AsteroidWorldReservations.Create(assets.Definitions, population, stations);
                var fieldPercent = 40;
                var layout = startup.AsteroidLayout ?? await AsteroidFieldGenerator.GenerateUniverseAsync(assets.Definitions,
                    universe, reservations, GameConfig.AsteroidLayoutVariantCount, GameConfig.AsteroidLayoutMemoryBytes,
                    YieldFrame, cancellation, progress: (completed, total) => fieldPercent = 40 + (total == 0 ? 0 : 24 * completed / total),
                    frequency: startup.AsteroidFrequency, status: (step, detail) => session.SessionInitialization.Report(fieldPercent, step, detail));
                if (startup.AsteroidLayout != null)
                    session.SessionInitialization.Report(64, "Asteroid fields: using supplied arrangements");
                cancellation.ThrowIfCancellationRequested();
                _pendingStartupData = startup with { Population = population, AsteroidLayout = layout, Universe = universe, Stations = stations };
            }
        });
        if (!IsInsideTree() || generation != _navigationGeneration || session.State == SessionState.Stopped) return;
        session.SessionInitialization.Report(65, "Loading the game scene and player interface...");
        try { ChangeScene(GameFlowSceneProvider.MainGameScene, GameFlowState.Loading); }
        catch (Exception error) { session.Fail($"Cannot load game: {error.Message}"); }
    }
    
    public event Action<GameFlowState>? StateChanged;

    private void SetState(GameFlowState state)
    {
        if (_gameFlowState == state) return;
        _gameFlowState = state;
        if (state == GameFlowState.Loading)
            ModalController.Instance.ShowLoadingScreen(() =>
                SessionCoordinator?.SessionInitialization.Progress ?? (0, "Loading session..."),
                () => SessionCoordinator?.SessionInitialization.LoadingSteps ?? Array.Empty<string>());
        else
            ModalController.Instance.HideLoadingScreen();
        Logger.Info($"Game flow: {state}");
        StateChanged?.Invoke(state);
    }

    private void CompleteLoading()
    {
        if (_gameFlowState == GameFlowState.Loading && SessionCoordinator?.State == SessionState.Active)
            SetState(GameFlowState.InGame);
    }
    
    public GameFlowState GameFlowState => _gameFlowState;

    protected override void OnEnterTree()
    {
        GetTree().SceneChanged += OnSceneChanged;
    }

    protected override void OnExitTree()
    {
        SessionCoordinator?.Stop();
        ++_navigationGeneration;
        AsteroidPreparation.Shutdown();
        _pendingStartupData = null;
        GetTree().SceneChanged -= OnSceneChanged;
    }


    public void QuitToStartMenu(string? reason = null, int delayMs = 35)
    {
        _pendingStartupData = null;
        SetState(GameFlowState.Disconnecting);
        SessionCoordinator?.Stop();
        
        if (!string.IsNullOrEmpty(reason))
        {
            Logger.Debug(
                $"{nameof(GameFlowManager)}.{nameof(QuitToStartMenu)} quit triggered with {nameof(reason)}={reason}.");
        }

        Instance.CallDeferred(nameof(Instance.StartQuitAsync), delayMs, ++_navigationGeneration);
    }

    public void QuitToStartMenuBlocking(string reason, bool showAsError = true)
    {
        _pendingStartupData = null;
        SetState(GameFlowState.Disconnecting);
        SessionCoordinator?.Stop();
        PresentSessionResult(reason, showAsError);
    }

    private void PresentSessionFailure(string reason)
    {
        _pendingStartupData = null;
        SetState(GameFlowState.Disconnecting);
        PresentSessionResult(reason, true);
    }

    private void PresentSessionResult(string reason, bool showAsError)
    {
        Logger.Debug(
            $"{nameof(GameFlowManager)}.{nameof(QuitToStartMenuBlocking)} graceful quit triggered with {nameof(reason)}={reason}.");

        var combinedReason = showAsError
            ? $"Error: {reason}\nClick to return to Main Menu."
            : $"Success: {reason}\nClick to return to Main Menu.";
        if (showAsError)
        {
            Logger.Error(combinedReason);
        }
        else
        {
            Logger.Debug(
                $"{nameof(GameFlowManager)}.{nameof(QuitToStartMenuBlocking)} completed with {nameof(combinedReason)}={combinedReason}.");
        }

        var generation = ++_navigationGeneration;
        ModalController.Instance.ShowAlert(
            // TODO use a proper Provider class
            GD.Load<Texture2D>("res://assets/mocks/mock_icon.png"),
            showAsError ? "Error" : "Success",
            combinedReason,
            () => CallDeferred(nameof(QuitToStartMenuInternal), generation));
    }

    public void QuitGame(string reason)
    {
        Logger.Debug($"{nameof(GameFlowManager)}.{nameof(QuitGame)} requested with {nameof(reason)}={reason}.");
        SetState(GameFlowState.Disconnecting);
        SessionCoordinator?.Stop();
        if (SteamworksHelper.Instance != null) SteamworksHelper.ShutdownSteam();
        Logger.Debug($"{nameof(GameFlowManager)}.{nameof(QuitGame)} completed Steam shutdown.");
        Instance.CallDeferred(nameof(QuitGameInternal));
    }

    private void QuitGameInternal()
    {
        GetTree().Quit();
    }

    private async void StartQuitAsync(int delayMs, long generation)
    {
        await Task.Delay(Math.Max(0, delayMs));
        if (!IsInsideTree() || generation != _navigationGeneration) return;
        CallDeferred(nameof(QuitToStartMenuInternal), generation);
    }

    public void StartGame(NetworkRole networkRole, NetworkType networkType)
    {
        StartNetworkGame(new NetworkStartupData(networkRole, networkType,
            GameConfig.MaxPlayers, GameConfig.ConnectionTimeout,
            GameConfig.ServerIpAddress, GameConfig.Port));
    }

    private void QuitToStartMenuInternal(long generation)
    {
        if (generation != _navigationGeneration) return;
        Logger.Debug($"{nameof(GameFlowManager)}.{nameof(QuitToStartMenuInternal)} returning to start menu.");
        ChangeScene(GameFlowSceneProvider.StartMenuScene, GameFlowState.StartMenu);
    }

    public void QuitWithOsError(string reason)
    {
        Logger.Error($"Error: {reason}");
        if (DisplayServer.GetName() != "headless") OS.Alert($"Error: {reason}");
        if (!Engine.IsEditorHint())
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            tree?.Quit(1);
        }
    }


    private void ChangeScene(PackedScene scene, GameFlowState targetState)
    {
        ++_navigationGeneration;

        var error = GetTree().ChangeSceneToPacked(scene);

        if (error != Error.Ok)
        {
            _pendingStartupData = null;
            Logger.Error(
                $"{nameof(GameFlowManager)} scene change failed with {nameof(error)}={error}."
            );
            if (targetState == GameFlowState.Loading) SessionCoordinator?.Fail($"Cannot load game: {error}");
            return;
        }
    }

    private void OnSceneChanged()
    {
        if (_gameFlowState == GameFlowState.Disconnecting &&
            GetTree().CurrentScene?.SceneFilePath == GameFlowSceneProvider.StartMenuScene.ResourcePath)
            SetState(GameFlowState.StartMenu);
    }
}
