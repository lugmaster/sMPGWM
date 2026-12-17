using System;
using Godot;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.GameConfigSystem;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

public partial class UniverseMapView : HBoxContainer
{
    private readonly Label[] _playerLabels = new Label[10];
    private readonly int[] _shownPeers = new int[10];
    private readonly Vector2I[] _shownPositions = new Vector2I[10];
    private readonly bool[] _shownAlive = new bool[10];
    private readonly bool[] _shownLocal = new bool[10];
    private UniverseMapPlot _plot = null!;
    private Label _summary = null!;
    private Label _waypointStatus = null!;
    private ShipSensorController? _sensors;
    private NavigationWaypoint? _shownWaypoint;
    private bool _shownWaypointAvailable;
    private bool _waypointStatusDirty = true;
    private GameWorld? _world;
    private UniverseSystem.CelestialPresenter? _celestialPresentation;
    internal UniverseSystem.CelestialPresenter? CelestialPresentation
    {
        get => _celestialPresentation;
        set { _celestialPresentation = value; if (_plot != null) _plot.CelestialPresentation = value; }
    }
    private UniverseSystem.UniverseManifest? _shownUniverse;
    private double _elapsed;

    internal void Bind(GameWorld? world)
    {
        _world = world;
        _waypointStatusDirty = true;
        if (!IsNodeReady()) return;
        _plot.Bind(world);
        Refresh();
    }

    internal void BindSensors(ShipSensorController? sensors)
    {
        _sensors = sensors;
        _waypointStatusDirty = true;
        if (!IsNodeReady()) return;
        _plot.BindSensors(sensors);
        RefreshWaypoint();
    }

    public override void _Ready()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", 18);
        _plot = new UniverseMapPlot
        {
            Name = "Plot", CustomMinimumSize = new Vector2(160, 120),
            SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill,
            TooltipText = "Left click: mark a waypoint. Left drag: pan. Right click: clear the waypoint. Mouse wheel: zoom."
        };
        AddChild(_plot);
        var crewScroll = new ScrollContainer
        {
            Name = "CrewScroll", ThemeTypeVariation = "SectionScroll", CustomMinimumSize = new Vector2(246, 0),
            SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        AddChild(crewScroll);
        var roster = new VBoxContainer
        {
            Name = "Players", SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill
        };
        roster.AddThemeConstantOverride("separation", 8);
        crewScroll.AddChild(roster);
        roster.AddChild(new Label { Text = "Crew positions", ThemeTypeVariation = "SectionTitle" });
        for (var i = 0; i < _playerLabels.Length; i++)
        {
            var label = new Label { Name = "Player" + i, Visible = false };
            label.AddThemeFontSizeOverride("font_size", 12);
            _playerLabels[i] = label;
            roster.AddChild(label);
        }
        roster.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        _summary = new Label { Name = "Summary", Text = "Waiting for universe…" };
        roster.AddChild(_summary);
        roster.AddChild(new Label { Text = "Legend", ThemeTypeVariation = "SectionTitle" });
        var legend = new RichTextLabel { FitContent = true, ScrollActive = false, MouseFilter = MouseFilterEnum.Ignore };
        roster.AddChild(legend);
        AddMarker(legend, UniverseMapPlot.SunColor, "Suns");
        AddMarker(legend, UniverseMapPlot.PlanetColor, "Planets");
        AddMarker(legend, UniverseMapPlot.MoonColor, "Moons");
        AddMarker(legend, UniverseMapPlot.AsteroidColor, "Asteroid fields");
        legend.AddText("+    Starting position");
        var orbits = new CheckButton { Text = "Show orbits", ButtonPressed = true };
        orbits.Toggled += enabled => { _plot.ShowOrbits = enabled; _plot.QueueRedraw(); };
        roster.AddChild(orbits);
        if (GameConfig.Development)
        {
            var mapReveal = new CheckButton { Name = "DevMapReveal", Text = "Dev map reveal", ButtonPressed = GameConfig.UseDevMapReveal };
            mapReveal.Toggled += enabled => { GameConfig.UseDevMapReveal = enabled; _plot.QueueRedraw(); };
            roster.AddChild(mapReveal);
            var asteroidReveal = new CheckButton { Name = "DevAsteroidReveal", Text = "Dev asteroid reveal", ButtonPressed = GameConfig.UseDevAsteroidReveal };
            asteroidReveal.Toggled += enabled => { GameConfig.UseDevAsteroidReveal = enabled; _plot.QueueRedraw(); };
            roster.AddChild(asteroidReveal);
        }
        roster.AddChild(new HSeparator());
        roster.AddChild(new Label { ThemeTypeVariation = "Muted", Text = "Mouse wheel: zoom\nLeft drag: pan\nLeft click: mark waypoint\nRight click: clear waypoint" });
        _waypointStatus = new Label
        {
            Name = "WaypointStatus", CustomMinimumSize = new Vector2(200, 0),
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        roster.AddChild(_waypointStatus);
        _plot.CelestialPresentation = _celestialPresentation;
        _plot.Bind(_world);
        _plot.BindSensors(_sensors);
        Refresh();
    }

    private static void AddMarker(RichTextLabel legend, Color color, string text)
    {
        legend.PushColor(color);
        legend.AddText("●");
        legend.Pop();
        legend.AddText("    " + text + "\n");
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        _elapsed += delta;
        if (_elapsed < .1) return;
        _elapsed = 0;
        Refresh();
    }

    private void Refresh()
    {
        if (!ReferenceEquals(_shownUniverse, _world?.Universe))
        {
            _shownUniverse = _world?.Universe;
            _waypointStatusDirty = true;
            _summary.Text = _shownUniverse == null ? "Waiting for universe…" :
                $"Universe bounds\n{_shownUniverse.Bounds.X:N0} × {_shownUniverse.Bounds.Y:N0}";
        }
        var count = 0;
        if (_world != null)
        {
            foreach (var player in _world.Participants)
            {
                if (count == _playerLabels.Length) break;
                var label = _playerLabels[count];
                var ship = player.ControlledShip;
                var alive = ship != null && GodotObject.IsInstanceValid(ship);
                if (alive && !ship!.ShipRuntime.IsVisibleTo(_world.LocalParticipant?.ControlledShip?.ShipRuntime)) continue;
                var position = alive ? ship!.Position : player.SpawnOrigin;
                var rounded = new Vector2I((int)MathF.Round(position.X), (int)MathF.Round(position.Y));
                var local = ReferenceEquals(player, _world.LocalParticipant);
                if (!label.Visible || _shownPeers[count] != player.ControllingPeerId ||
                    _shownPositions[count] != rounded || _shownAlive[count] != alive || _shownLocal[count] != local)
                {
                    var name = local ? "You" : "Pilot " + player.ControllingPeerId;
                    label.Text = alive ? $"{count + 1} · {name}\n{rounded.X:N0}, {rounded.Y:N0}" : $"{count + 1} · {name}\nRespawning";
                    label.Modulate = UniverseMapPlot.PlayerColor(player.ControllingPeerId, local);
                    _shownPeers[count] = player.ControllingPeerId;
                    _shownPositions[count] = rounded;
                    _shownAlive[count] = alive;
                    _shownLocal[count] = local;
                }
                label.Show();
                count++;
            }
        }
        for (var i = count; i < _playerLabels.Length; i++) _playerLabels[i].Hide();
        RefreshWaypoint();
        _plot.QueueRedraw();
    }

    private void RefreshWaypoint()
    {
        var sensors = ReferenceEquals(_sensors?.World, _world) ? _sensors : null;
        var waypoint = sensors?.Waypoint;
        var available = sensors?.IsAvailable == true;
        if (!_waypointStatusDirty && _shownWaypoint == waypoint && _shownWaypointAvailable == available) return;
        _waypointStatusDirty = false;
        _shownWaypoint = waypoint;
        _shownWaypointAvailable = available;
        if (waypoint is not { } marker)
        {
            _waypointStatus.Text = available ? "No waypoint marked" : "Waypoints require an active radar scanner";
            return;
        }
        var name = "Position";
        if (_world?.Universe is { } universe && marker.CelestialIndex >= 0 && marker.CelestialIndex < universe.Bodies.Length)
            name = universe.Celestials[universe.Bodies[marker.CelestialIndex].CelestialIndex].Name;
        _waypointStatus.Text = $"Waypoint: {name}\n{marker.Position.X:N0}, {marker.Position.Y:N0}" +
            (available ? "" : "\nScanner offline");
    }
}
