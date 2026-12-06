using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GameFlowSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.SteamSystem;
using sMPGWM.Scripts.UtilitySystem;
using SteamworksHelper = sMPGWM.Scripts.SteamSystem.SteamworksHelper;

namespace sMPGWM.Scripts.StartMenuSystem;

public partial class StartMenuManager : AbstractSingleton<StartMenuManager>
{
    private static readonly ContextLogger Log = new(nameof(StartMenuManager));

    public void ShowJoinGameMenu()
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug("Opening join game menu.");
        NavigateTo(StartMenuProvider.CreateJoinGameMenu());
    }
    
    public void ShowJoinLanGameMenu()
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug("Opening join lan game menu.");
        NavigateTo(StartMenuProvider.CreateJoinLanGameMenu());
    }
    
    public void ShowJoinSteamGameMenu()
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug("Opening join steam game menu.");
        SteamworksHelper.Instance.SubscribeLobbyEvents();
        NavigateTo(StartMenuProvider.CreateJoinSteamGameMenu());
    }
    
    public void ShowHostGameMenu()
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug("Opening host game menu.");
        NavigateTo(StartMenuProvider.CreateHostGameMenu());
    }
    
    public void ShowHostLanGameMenu()
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug("Opening host lan game menu.");
        NavigateTo(StartMenuProvider.CreateHostLanGameMenu());
    }
    
    public void ShowHostSteamGameMenu()
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug("Opening host steam game menu.");
        SteamworksHelper.Instance.SubscribeLobbyEvents();
        NavigateTo(StartMenuProvider.CreateHostSteamGameMenu());
    }

    public void ShowSettingsMenu()
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug("Opening settings menu.");
        NavigateTo(StartMenuProvider.CreateSettingsMenu());
    }

    public void InitializeGame(NetworkRole networkRole, NetworkType networkType)
    {
        GameFlowManager.Instance.StartGame(networkRole, networkType);
    }
    
    public void StartSteamGame(NetworkRole role, ulong lobbyId = 0)
    {
        GameFlowManager.Instance.StartNetworkGame(new NetworkStartupData(role, NetworkType.Steam,
            GameConfig.MaxPlayers,
            GameConfig.ConnectionTimeout, LobbyId: lobbyId));
    }

    private readonly Stack<Control> _screenHistory = new();

    private Control _currentScreen = null!;

    public void RegisterInitialScreen(Control screen)
    {
        ArgumentNullException.ThrowIfNull(screen);

        if (_currentScreen != null)
        {
            Log.Error("Cannot register the initial screen twice.");
            throw new InvalidOperationException("Initial screen is already registered.");
        }

        _currentScreen = screen;
        _currentScreen.Visible = true;

        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Initial screen ready: {screen.Name}.");
    }

    public void NavigateTo(Control nextScreen)
    {
        ArgumentNullException.ThrowIfNull(nextScreen);

        if (_currentScreen == null)
        {
            Log.Error("Cannot navigate: no current screen is registered.");
            throw new InvalidOperationException("No current screen registered.");
        }

        var parent = _currentScreen.GetParent();

        if (parent == null)
        {
            Log.Error($"Cannot navigate: current screen {_currentScreen.Name} has no parent.");
            throw new InvalidOperationException(
                $"Current screen '{_currentScreen.Name}' has no parent.");
        }

        _currentScreen.Visible = false;
        _screenHistory.Push(_currentScreen);

        parent.AddChild(nextScreen);

        nextScreen.Visible = true;
        _currentScreen = nextScreen;

        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Opened screen {nextScreen.Name}; history depth={_screenHistory.Count}.");
    }

    public void GoBack()
    {
        if (_currentScreen == null)
        {
            Log.Error("Cannot navigate back: no current screen is registered.");
            throw new InvalidOperationException("No current screen registered.");
        }

        if (_screenHistory.Count == 0)
        {
            Log.Debug("Back navigation ignored: already at the initial screen.");
            return;
        }

        var oldScreen = _currentScreen;
        var previousScreen = _screenHistory.Pop();

        _currentScreen = previousScreen;
        _currentScreen.Visible = true;

        oldScreen.QueueFree();

        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Returned to screen {_currentScreen.Name}; history depth={_screenHistory.Count}.");
    }

    private bool CanGoBack()
    {
        return _screenHistory.Count > 0;
    }

    protected override void OnExitTree()
    {
        ClearManagedScreens();
    }

    private void ClearManagedScreens()
    {
        SafeQueueFree(_currentScreen);

        foreach (var screen in _screenHistory)
            SafeQueueFree(screen);

        _currentScreen = null!;
        _screenHistory.Clear();
    }

    private static void SafeQueueFree(Control screen)
    {
        if (screen == null)
            return;

        try
        {
            if (IsInstanceValid(screen) && !screen.IsQueuedForDeletion())
                screen.QueueFree();
        }
        catch (ObjectDisposedException e)
        {
            // Scene transitions can dispose nodes before the manager clears stale wrappers.
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Screen was already disposed during navigation cleanup: {e.Message}");
        }
    }
}
