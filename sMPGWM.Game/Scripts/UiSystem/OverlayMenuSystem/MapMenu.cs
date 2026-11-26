using Godot;
using sMPGWM.Scripts.WorldSystem;
using GameOverlayMenu = sMPGWM.Scripts.UtilitySystem.UiComponents.GameOverlayMenu;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

public partial class MapMenu : GameOverlayMenu
{
    protected override string ScreenTitle => "Navigation Map";
    private UniverseMapView? _view;
    private GameWorld? _world;

    internal void Bind(GameWorld? world)
    {
        _world = world;
        _view?.Bind(world);
    }

    protected override void OnReady()
    {
        base.OnReady();
        _view = new UniverseMapView { Name = "UniverseMap" };
        GetNode<Container>("%ContentContainer").AddChild(_view);
        _view.Bind(_world);
    }

    public override void _ExitTree()
    {
        Bind(null);
        base._ExitTree();
    }
}
