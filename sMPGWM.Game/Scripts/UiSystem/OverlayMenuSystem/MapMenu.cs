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
    private Control? _windowRow;
    private ScrollContainer? _windowArea;
    private Control? _windowHost;
    private Control? _panel;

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
        _panel = GetNode<Control>("CenterContainer/MenuPanel");
        _windowRow = GetParent() as Control;
        _windowArea = _windowRow?.GetParent() as ScrollContainer;
        if (_windowArea != null)
        {
            _windowHost = _windowArea.GetParentControl();
            if (_windowHost != null) _windowHost.Resized += ResizeToAvailableArea;
            _windowArea.Resized += ResizeToAvailableArea;
            _windowRow!.Resized += ResizeToAvailableArea;
            ResizeToAvailableArea();
        }
    }

    private void ResizeToAvailableArea()
    {
        if (_windowArea == null || _panel == null) return;
        var area = _windowArea.GetGlobalRect();
        if (_windowHost != null) area.Size = area.Size.Min(_windowHost.Size);
        if (_windowArea.GetVScrollBar().Visible)
            area.Size -= new Vector2(_windowArea.GetVScrollBar().Size.X, 0);
        var visible = area;
        for (var ancestor = _windowArea.GetParent(); ancestor != null; ancestor = ancestor.GetParent())
            if (ancestor is Control { ClipContents: true } control)
                visible = visible.Intersection(control.GetGlobalRect());

        // The window row is centered inside its scroll area, which may extend beyond a clipped parent.
        var center = area.GetCenter();
        var available = (center - visible.Position).Min(visible.End - center) * 2;
        _panel.CustomMinimumSize = available.Max(Vector2.Zero).Floor();
        CustomMinimumSize = _panel.GetCombinedMinimumSize();
        // Replay the full-rect allocation after lowering the minimum that previously clamped it.
        if (_windowHost != null) _windowArea.Size = _windowHost.Size;
    }

    public override void _ExitTree()
    {
        if (_windowArea != null)
        {
            if (_windowHost != null) _windowHost.Resized -= ResizeToAvailableArea;
            _windowArea.Resized -= ResizeToAvailableArea;
            _windowRow!.Resized -= ResizeToAvailableArea;
        }
        Bind(null);
        BindSensors(null);
        base._ExitTree();
    }
}
