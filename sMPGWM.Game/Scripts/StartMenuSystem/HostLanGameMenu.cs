using Godot;
using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Scripts.StartMenuSystem;

public partial class HostLanGameMenu : BaseStartMenu
{
    protected override string ScreenTitle => "Host LAN Game";

    private Button _hostLanGameButton = null!;

    protected override void OnEnterTree()
    {
        base.OnEnterTree();
        _hostLanGameButton = GetNode<Button>("%HostLanGameButton");
    }

    protected override void OnReady()
    {
        base.OnReady();
        GetNode<HostUniverseSetup>("%UniverseSetup").BindHost(_hostLanGameButton);
        _hostLanGameButton.Pressed += OnHostLanGameButtonPressed;
    }

    private void OnHostLanGameButtonPressed()
    {
        GetNode<HostUniverseSetup>("%UniverseSetup").Host(NetworkType.Lan);
    }
}