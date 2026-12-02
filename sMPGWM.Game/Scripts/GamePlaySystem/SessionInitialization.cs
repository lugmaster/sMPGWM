using System;
using System.Threading;
using System.Threading.Tasks;

namespace sMPGWM.Scripts.GamePlaySystem;

internal sealed class SessionInitialization(Action complete, Action<string> fail)
{
    private readonly CancellationTokenSource _cancellation = new();
    private int _completedAppearances;
    private int _totalAppearances;
    public SessionInitializationStage Stage { get; private set; }
    public (int Percent, string Text) Progress => Stage switch
    {
        SessionInitializationStage.PreparingDefinitions => (10, "Preparing definitions and compatibility..."),
        SessionInitializationStage.DefinitionsReady => (30, "Loading world resources..."),
        SessionInitializationStage.PreparingAsteroidAssets => (30 + (_totalAppearances == 0 ? 0 : 9 * _completedAppearances / _totalAppearances),
            $"Preparing asteroids ({_completedAppearances}/{_totalAppearances})..."),
        SessionInitializationStage.AsteroidAssetsReady => (39, "Asteroid assets ready"),
        SessionInitializationStage.Constructing => (40, "Constructing session and bindings..."),
        SessionInitializationStage.AwaitingSynchronization => (60, "Synchronizing world and player state..."),
        SessionInitializationStage.Binding => (99, "Finalizing session..."),
        SessionInitializationStage.PreparingInventory => (95, "Preparing inventory..."),
        SessionInitializationStage.InventoryReady => (98, "Inventory ready"),
        SessionInitializationStage.Ready => (100, "Ready"),
        _ => (0, "Loading session...")
    };

    public void PrepareDefinitions(Action prepare)
    {
        if (Stage != SessionInitializationStage.Created) return;
        Stage = SessionInitializationStage.PreparingDefinitions;
        try
        {
            prepare();
            if (Stage == SessionInitializationStage.PreparingDefinitions)
                Stage = SessionInitializationStage.DefinitionsReady;
        }
        catch (Exception error) { fail($"Definition preparation failed: {error.Message}"); }
    }

    public void Construct(Action construct)
    {
        if (Stage != SessionInitializationStage.AsteroidAssetsReady)
            throw new InvalidOperationException("Session definitions and asteroid assets have not been prepared.");
        Stage = SessionInitializationStage.Constructing;
        construct();
        if (Stage == SessionInitializationStage.Constructing)
            Stage = SessionInitializationStage.AwaitingSynchronization;
    }

    public async Task PrepareAsteroidAssets(Func<Action<int, int>, CancellationToken, Task> prepare)
    {
        if (Stage != SessionInitializationStage.DefinitionsReady) return;
        Stage = SessionInitializationStage.PreparingAsteroidAssets;
        try
        {
            await prepare((completed, total) =>
            {
                if (Stage != SessionInitializationStage.PreparingAsteroidAssets) return;
                _completedAppearances = completed;
                _totalAppearances = total;
            }, _cancellation.Token);
            if (Stage == SessionInitializationStage.PreparingAsteroidAssets)
                Stage = SessionInitializationStage.AsteroidAssetsReady;
        }
        catch (OperationCanceledException) when (_cancellation.IsCancellationRequested) { }
        catch (Exception error) { if (Stage != SessionInitializationStage.Stopped) fail($"Asteroid preparation failed: {error.Message}"); }
    }

    public async Task PrepareInventory(Func<CancellationToken, Task> prepare)
    {
        if (Stage != SessionInitializationStage.AwaitingSynchronization) return;
        Stage = SessionInitializationStage.PreparingInventory;
        try
        {
            await prepare(_cancellation.Token);
            _cancellation.Token.ThrowIfCancellationRequested();
            if (Stage == SessionInitializationStage.PreparingInventory)
                Stage = SessionInitializationStage.InventoryReady;
        }
        catch (OperationCanceledException) when (_cancellation.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (Stage != SessionInitializationStage.Stopped)
                fail($"Inventory preparation failed: {error.Message}");
        }
    }

    public void Synchronize(Action bindAndActivate)
    {
        if (Stage != SessionInitializationStage.InventoryReady) return;
        Stage = SessionInitializationStage.Binding;
        try
        {
            bindAndActivate();
            if (Stage != SessionInitializationStage.Binding) return;
            Stage = SessionInitializationStage.Ready;
            complete();
        }
        catch (Exception error) { fail($"Session readiness failed: {error.Message}"); }
    }

    public void Stop()
    {
        Stage = SessionInitializationStage.Stopped;
        _cancellation.Cancel();
    }
}
