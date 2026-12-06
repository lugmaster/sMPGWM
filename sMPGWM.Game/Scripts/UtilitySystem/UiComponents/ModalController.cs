using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.UiSystem;

namespace sMPGWM.Scripts.UtilitySystem.UiComponents;

public partial class ModalController : AbstractSingleton<ModalController>
{
    private CanvasLayer? _loadingLayer;
    private LoadingScreen? _loadingScreen;
    internal bool IsLoading => _loadingScreen != null;
    private Func<(double Percent, string Message)>? _loadingProgress;
    private Func<IReadOnlyList<string>>? _loadingSteps;
    private readonly PackedScene _alertScene = GD.Load<PackedScene>("res://scenes/ui/player_hud/alert_modal.tscn");

    public void ShowAlert(Texture2D titleIcon, string titleLabel, string message, Action onConfirmed)
        => ShowActionAlert(titleIcon, titleLabel, message, "OK", false, onConfirmed);

    public AlertModal ShowActionAlert(Texture2D titleIcon, string titleLabel, string message,
        string buttonTitle, bool required, Action onConfirmed)
    {
        // Own a canvas so alerts also work when the game's UiCanvas is unavailable (e.g. loading failed).
        // The layer is freed with the alert; keep this unless a shared, persistent UI host becomes useful.
        var layer = new CanvasLayer { Layer = 100, ProcessMode = ProcessModeEnum.Always };
        var alert = _alertScene.Instantiate<AlertModal>();
        alert.Configure(titleIcon, titleLabel, message);
        alert.ConfigureConfirmation(buttonTitle, required);
        alert.OnMenuClosed += onConfirmed;
        alert.TreeExited += layer.QueueFree;
        AddChild(layer);
        layer.AddChild(alert);
        return alert;
    }

    public void ShowLoadinScreen()
    {
        ShowLoadingScreen(() => (0, "Loading game..."));
    }

    public void ShowLoadingScreen(Func<(double Percent, string Message)> progressProvider,
        Func<IReadOnlyList<string>>? stepsProvider = null)
    {
        _loadingProgress = progressProvider;
        _loadingSteps = stepsProvider;
        if (_loadingLayer != null) return;
        _loadingLayer = new CanvasLayer { Layer = int.MaxValue, ProcessMode = ProcessModeEnum.Always };
        _loadingScreen = GD.Load<PackedScene>("res://scenes/ui/loading_screen.tscn").Instantiate<LoadingScreen>();
        AddChild(_loadingLayer);
        _loadingLayer.AddChild(_loadingScreen);
        ProcessMode = ProcessModeEnum.Always;
        SetProcess(true);
        _Process(0);
    }

    public override void _Process(double delta)
    {
        if (_loadingScreen == null || _loadingProgress == null) return;
        var progress = _loadingProgress();
        _loadingScreen.UpdateProgress(progress.Percent, progress.Message);
        _loadingScreen.UpdateSteps(GameConfig.Development
            ? _loadingSteps?.Invoke() ?? Array.Empty<string>()
            : Array.Empty<string>());
    }

    public void HideLoadingScreen()
    {
        _loadingLayer?.Hide();
        _loadingLayer?.QueueFree();
        _loadingLayer = null;
        _loadingScreen = null;
        _loadingProgress = null;
        _loadingSteps = null;
        SetProcess(false);
    }
}
