using System;
using Godot;
using sMPGWM.Scripts.WorldSystem;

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
        if (!IsNodeReady()) return;
        _plot.Bind(world);
        Refresh();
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
            TooltipText = "Mouse wheel: zoom around the pointer. Scroll down to fit the entire universe."
        };
        AddChild(_plot);
        var crewScroll = new ScrollContainer
        {
            Name = "CrewScroll", CustomMinimumSize = new Vector2(200, 0),
            SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        AddChild(crewScroll);
        var roster = new VBoxContainer
        {
            Name = "Players", SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill
        };
        roster.AddThemeConstantOverride("separation", 4);
        crewScroll.AddChild(roster);
        roster.AddChild(new Label { Text = "CREW POSITIONS" });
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
        roster.AddChild(new Label { Text = "Gold · Suns\nBlue · Planets\nGrey · Moons\n+ · Starting position" });
        var orbits = new CheckButton { Text = "Show orbits", ButtonPressed = true };
        orbits.Toggled += enabled => { _plot.ShowOrbits = enabled; _plot.QueueRedraw(); };
        roster.AddChild(orbits);
        roster.AddChild(new Label { Text = "Mouse wheel: zoom\nLeft drag: pan" });
        _plot.CelestialPresentation = _celestialPresentation;
        _plot.Bind(_world);
        Refresh();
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
        _plot.QueueRedraw();
    }
}
