using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using Godot;
using sMPGWM.Scripts.GameFlowSystem;

namespace sMPGWM.Scripts.StartMenuSystem;

public partial class StartMenu : BaseStartMenu
{
    private static readonly ContextLogger Log = new(nameof(StartMenu));

    protected override string ScreenTitle => "SettingsMenu";
    private Button _joinButton = null!;
    private Button _hostButton = null!;
    private Button _settingsButton = null!;
    private Button _quitButton = null!;

    protected override void OnEnterTree()
    {
        base.OnEnterTree();

        _joinButton = GetNode<Button>("%JoinButton");
        _hostButton = GetNode<Button>("%HostButton");
        _settingsButton = GetNode<Button>("%SettingsButton");
        _quitButton = GetNode<Button>("%QuitButton");
    }

    protected override void OnReady()
    {
        base.OnReady();
        StartMenuManager.Instance.RegisterInitialScreen(this);

        _joinButton.Pressed += StartMenuManager.Instance.ShowJoinGameMenu;
        _hostButton.Pressed += StartMenuManager.Instance.ShowHostGameMenu;
        _settingsButton.Pressed += StartMenuManager.Instance.ShowSettingsMenu;
        _quitButton.Pressed += () => GameFlowManager.Instance.QuitGame("Pressed QuitGameButton");

        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"{nameof(StartMenu)}.{nameof(OnReady)} loaded.");
    }
}
