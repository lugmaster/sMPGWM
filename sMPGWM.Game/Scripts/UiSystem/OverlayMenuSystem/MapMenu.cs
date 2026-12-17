using Godot;
using sMPGWM.Scripts.WorldSystem;
using GameOverlayMenu = sMPGWM.Scripts.UtilitySystem.UiComponents.GameOverlayMenu;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

public partial class MapMenu : GameOverlayMenu
{
    protected override string ScreenTitle => "Navigation Map";
    private UniverseMapView? _view;
    private GameWorld? _world;
    private SensorSystem.ShipSensorController? _sensors;
    private UniverseSystem.CelestialPresenter? _celestialPresentation;
    internal UniverseSystem.CelestialPresenter? CelestialPresentation
    {
        get => _celestialPresentation;
        set { _celestialPresentation = value; if (_view != null) _view.CelestialPresentation = value; }
    }

    internal void Bind(GameWorld? world)
    {
        _world = world;
        _view?.Bind(world);
    }

    internal void BindSensors(SensorSystem.ShipSensorController? sensors)
    {
        _sensors = sensors;
        _view?.BindSensors(sensors);
    }

    protected override void OnReady()
    {
        base.OnReady();
        _view = new UniverseMapView { Name = "UniverseMap" };
        GetNode<Container>("%ContentContainer").AddChild(_view);
        _view.CelestialPresentation = _celestialPresentation;
        _view.Bind(_world);
        _view.BindSensors(_sensors);
    }

    public override void _ExitTree()
    {
        Bind(null);
        BindSensors(null);
        base._ExitTree();
    }
}
