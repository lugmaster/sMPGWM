using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace sMPGWM.Scripts.GamePlaySystem;

internal sealed class SessionInitialization(Action complete, Action<string> fail, Action<string, Exception> reportError)
{
    private static readonly ContextLogger Log = new(nameof(SessionInitialization));

    private readonly CancellationTokenSource _cancellation = new();
    private readonly List<string> _loadingSteps = new();
    private readonly List<string> _stepNames = new();
    private string _lastStep = "";
    public SessionInitializationStage Stage { get; private set; }
    public (int Percent, string Text) Progress { get; private set; } = (0, "Loading session...");
    public IReadOnlyList<string> LoadingSteps => _loadingSteps;

    public void Report(int percent, string step, string detail = "")
    {
        if (Stage is SessionInitializationStage.Stopped or SessionInitializationStage.Ready) return;
        var text = detail.Length == 0 ? step : $"{step} - {detail}";
        Progress = (Math.Max(Progress.Percent, Math.Clamp(percent, 0, 100)), text);
        if (_lastStep == step && _loadingSteps.Count > 0) _loadingSteps[^1] = text;
        else
        {
            var previous = _stepNames.IndexOf(step);
            if (previous >= 0)
            {
                _stepNames.RemoveAt(previous);
                _loadingSteps.RemoveAt(previous);
            }
            if (_loadingSteps.Count == 128)
            {
                _stepNames.RemoveAt(0);
                _loadingSteps.RemoveAt(0);
            }
            _stepNames.Add(step);
            _loadingSteps.Add(text);
            _lastStep = step;
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Loading {Progress.Percent}%: {text}");
        }
    }

    public void PrepareDefinitions(Action prepare)
    {
        if (Stage != SessionInitializationStage.Created) return;
        Stage = SessionInitializationStage.PreparingDefinitions;
        Report(2, "Checking configuration and catalogue compatibility...");
        try
        {
            prepare();
            if (Stage == SessionInitializationStage.PreparingDefinitions)
                Stage = SessionInitializationStage.DefinitionsReady;
        }
        catch (Exception error)
        {
            reportError("Definition preparation failed.", error);
            fail($"Definition preparation failed: {error.Message}");
        }
    }

    public void Construct(Action construct)
    {
        if (Stage != SessionInitializationStage.AsteroidAssetsReady)
            throw new InvalidOperationException("Session definitions and asteroid assets have not been prepared.");
        Stage = SessionInitializationStage.Constructing;
        Report(65, "Creating the game session...");
        construct();
        if (Stage == SessionInitializationStage.Constructing)
        {
            Stage = SessionInitializationStage.AwaitingSynchronization;
            Report(70, "Synchronizing universe, ships, loadouts, stations and asteroid fields...");
        }
    }

    public async Task PrepareAsteroidAssets(Func<Action<int, int>, CancellationToken, Task> prepare)
    {
        if (Stage != SessionInitializationStage.DefinitionsReady) return;
        Stage = SessionInitializationStage.PreparingAsteroidAssets;
        Report(10, "Preparing asteroid appearance assets...");
        try
        {
            await prepare((completed, total) =>
            {
                if (Stage != SessionInitializationStage.PreparingAsteroidAssets) return;
                Report(10 + (total <= 0 ? 0 : (int)(20L * completed / total)), "Preparing asteroid appearance assets...", $"{completed}/{total}");
            }, _cancellation.Token);
            if (Stage == SessionInitializationStage.PreparingAsteroidAssets)
                Stage = SessionInitializationStage.AsteroidAssetsReady;
        }
        catch (OperationCanceledException) when (_cancellation.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (Stage == SessionInitializationStage.Stopped) return;
            reportError("World asset preparation failed.", error);
            fail($"World asset preparation failed: {error.Message}");
        }
    }

    public async Task PrepareInventory(Func<CancellationToken, Task> prepare)
    {
        if (Stage != SessionInitializationStage.AwaitingSynchronization) return;
        Stage = SessionInitializationStage.PreparingInventory;
        Report(95, "Preparing inventory...");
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
            if (Stage == SessionInitializationStage.Stopped) return;
            reportError("Inventory preparation failed.", error);
            fail($"Inventory preparation failed: {error.Message}");
        }
    }

    public void Synchronize(Action bindAndActivate)
    {
        if (Stage != SessionInitializationStage.InventoryReady) return;
        Stage = SessionInitializationStage.Binding;
        Report(99, "Activating player controls and population spawners...");
        try
        {
            bindAndActivate();
            if (Stage != SessionInitializationStage.Binding) return;
            Report(100, "Ready");
            Stage = SessionInitializationStage.Ready;
            complete();
        }
        catch (Exception error)
        {
            reportError("Session readiness failed.", error);
            fail($"Session readiness failed: {error.Message}");
        }
    }

    public void Stop()
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Canceling initialization at stage={Stage}.");
        Stage = SessionInitializationStage.Stopped;
        _cancellation.Cancel();
    }
}
