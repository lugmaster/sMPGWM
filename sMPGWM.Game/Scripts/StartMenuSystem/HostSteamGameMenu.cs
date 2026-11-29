using Godot;
using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Scripts.StartMenuSystem;

public partial class HostSteamGameMenu : BaseStartMenu
{
    protected override string ScreenTitle => "Host Steam Game";

    private Button _hostSteamGameButton = null!;

    protected override void OnEnterTree()
    {
        base.OnEnterTree();
        _hostSteamGameButton = GetNode<Button>("%HostSteamGameButton");
    }

    protected override void OnReady()
    {
        base.OnReady();
        GetNode<HostUniverseSetup>("%UniverseSetup").BindHost(_hostSteamGameButton);
        _hostSteamGameButton.Pressed += OnHostSteamGameButtonPressed;
    }

    private void OnHostSteamGameButtonPressed()
    {
        GetNode<HostUniverseSetup>("%UniverseSetup").Host(NetworkType.Steam);
    }
}