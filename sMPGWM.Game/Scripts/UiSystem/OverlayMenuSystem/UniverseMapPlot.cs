using System;
using Godot;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

public partial class UniverseMapPlot : Control
{
    private static readonly Color SunColor = new(1, .77f, .3f);
    private static readonly Color PlanetColor = new(.43f, .7f, 1);
    private static readonly Color MoonColor = new(.48f, .55f, .65f);
    private static readonly string[] MarkerLabels = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "10"];
    private GameWorld? _world;
    private UniverseManifest? _preview;
    private bool[] _previewDiscovered = Array.Empty<bool>();
    private CelestialPresenter? _previewPresentation;
    internal void SetPreview(UniverseManifest? universe)
    {
        _preview = universe;
        _previewDiscovered = universe == null ? Array.Empty<bool>() : new bool[universe.Bodies.Length];
        if (universe != null)
        {
            var reveal = GameConfigSystem.GameConfig.Development && GameConfigSystem.GameConfig.UseDevMapReveal;
            for (var i = 0; i < universe.Bodies.Length; i++)
            {
                var body = universe.Bodies[i];
                var radius = body.CoreRadius * 1.1f / GameConfigSystem.GameConfig.CelestialParallaxFactor;
                _previewDiscovered[i] = reveal || universe.SpawnPosition.DistanceSquaredTo(body.Position) <= radius * radius;
            }
        }
        if (IsNodeReady()) ConfigurePreviewPresentation();
        QueueRedraw();
    }

    private void ConfigurePreviewPresentation()
    {
        if (_preview == null)
        {
            _previewPresentation?.Free();
            _previewPresentation = null;
            SetProcess(false);
            return;
        }
        if (_previewPresentation == null)
        {
            _previewPresentation = new CelestialPresenter { Name = "PreviewPresentation", MapOnly = true };
            AddChild(_previewPresentation);
        }
        _previewPresentation.Configure(_preview);
        UpdatePreviewVisibility();
        SetProcess(true);
    }

    private void UpdatePreviewVisibility()
    {
        if (_previewPresentation != null)
            _previewPresentation.SetProcess(IsVisibleInTree() && !_previewPresentation.AreMapTexturesReady);
    }

    private bool IsDiscovered(int index) => _preview != null
        ? _previewDiscovered[index] : _world!.DiscoveredCelestials[index];

    internal CelestialPresenter? CelestialPresentation { get; set; }
    private UniverseManifest? _shownUniverse;
    private Rect2 _overviewBounds;
    private Vector2 _center;
    private float _zoom = 1;
    private bool _dragging;
    private bool _panned;
    public bool ShowOrbits { get; set; } = true;

    public override string _GetTooltip(Vector2 atPosition)
    {
        if (!TryGetProjection(out var projection)) return "";
        var universe = (_preview ?? _world!.Universe!);
        for (var i = universe.Bodies.Length - 1; i >= 0; i--)
        {
            var body = universe.Bodies[i];
            if (!IsDiscovered(i)) continue;
            var radius = body.CoreRadius * projection.Scale / GameConfigSystem.GameConfig.CelestialParallaxFactor;
            if (atPosition.DistanceSquaredTo(projection.Project(body.Position)) <= radius * radius)
                return $"{universe.Orbs[body.OrbIndex].Name} ({body.Role})\nSize: {body.CoreRadius * 2:N0}";
        }
        return "";
    }

    internal void Bind(GameWorld? world)
    {
        if (!ReferenceEquals(_world, world)) _zoom = 1;
        _world = world;
        QueueRedraw();
    }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop;
        MouseForcePassScrollEvents = false;
        ClipContents = true;
        VisibilityChanged += UpdatePreviewVisibility;
        ConfigurePreviewPresentation();
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        QueueRedraw();
        if (_previewPresentation?.AreMapTexturesReady != false) SetProcess(false);
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
        {
            _dragging = button.Pressed;
            AcceptEvent();
            return;
        }
        if (@event is InputEventMouseMotion motion && _dragging)
        {
            if ((motion.ButtonMask & MouseButtonMask.Left) == 0) { _dragging = false; return; }
            if (TryGetProjection(out var dragProjection))
            {
                _center = dragProjection.Unproject(Size * .5f) - motion.Relative / dragProjection.Scale;
                _panned = true;
                QueueRedraw();
            }
            AcceptEvent();
            return;
        }
        if (@event is not InputEventMouseButton { Pressed: true } wheel ||
            wheel.ButtonIndex is not (MouseButton.WheelUp or MouseButton.WheelDown)) return;
        AcceptEvent();
        if (!TryGetProjection(out var projection)) return;
        var steps = wheel.Factor > 0 && double.IsFinite(wheel.Factor) ? Math.Min(wheel.Factor, 32) : 1;
        var direction = wheel.ButtonIndex == MouseButton.WheelUp ? 1 : -1;
        var zoom = Math.Clamp(_zoom * (float)Math.Pow(1.2, steps * direction), 1, 32);
        if (zoom == _zoom) return;
        var anchor = projection.Unproject(wheel.Position);
        _center = anchor + (Size * .5f - wheel.Position) / (projection.Scale * (zoom / _zoom));
        _zoom = zoom;
        _panned = zoom > 1;
        QueueRedraw();
    }

    private bool TryGetProjection(out UniverseMapProjection projection)
    {
        projection = default;
        if ((_preview ?? _world?.Universe) is not { } universe || Size.X <= 36 || Size.Y <= 36) return false;
        if (!ReferenceEquals(_shownUniverse, universe))
        {
            _shownUniverse = universe;
            _zoom = 1;
            _panned = false;
        }
        if (_zoom == 1 && !_panned)
        {
            _overviewBounds = new Rect2(Vector2.Zero, universe.Bounds);
            if (_world != null)
            foreach (var player in _world.Participants)
            {
                var ship = player.ControlledShip;
                if (ship != null && GodotObject.IsInstanceValid(ship)) _overviewBounds = _overviewBounds.Expand(ship.Position);
            }
        }
        projection = new UniverseMapProjection(_overviewBounds, Size, 18);
        if (_zoom > 1 || _panned) projection = projection.Zoomed(_zoom, _center, Size * .5f);
        return true;
    }

    internal static Color PlayerColor(int peer, bool local)
    {
        if (local) return new Color(.35f, 1, .8f);
        var hash = unchecked((uint)peer * 2654435761u);
        return Color.FromHsv(hash % 360 / 360f, .55f, 1);
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(.025f, .035f, .06f));
        if (!TryGetProjection(out var projection)) return;
        var universe = (_preview ?? _world!.Universe!);
        var bodyScale = projection.Scale / GameConfigSystem.GameConfig.CelestialParallaxFactor;
        var topLeft = projection.Project(Vector2.Zero);
        DrawRect(new Rect2(topLeft, universe.Bounds * projection.Scale), new Color(.15f, .2f, .3f), false);
        if (ShowOrbits)
            foreach (var body in universe.Bodies)
            {
                if (body.ParentId < 0) continue;
                foreach (var parent in universe.Bodies)
                    if (parent.Id == body.ParentId)
                    {
                        DrawArc(projection.Project(parent.Position), body.Position.DistanceTo(parent.Position) * projection.Scale,
                            0, Mathf.Tau, 128, new Color(.25f, .35f, .5f, .45f), 1, true);
                        break;
                    }
            }
        for (var i = 0; i < universe.Bodies.Length; i++)
        {
            var body = universe.Bodies[i];
            var presentation = _preview != null ? _previewPresentation : CelestialPresentation;
            if (IsDiscovered(i) && presentation?.MapTextures[i] is { } texture)
            {
                var radius = body.Radius * bodyScale;
                DrawTextureRect(texture, new Rect2(projection.Project(body.Position) - Vector2.One * radius, Vector2.One * radius * 2), false);
                continue;
            }
            var color = body.Role switch
            {
                UniverseBodyRole.Sun => SunColor,
                UniverseBodyRole.Planet => PlanetColor,
                _ => MoonColor
            };
            DrawCircle(projection.Project(body.Position), body.CoreRadius * bodyScale, color);
        }
        var spawn = projection.Project(universe.SpawnPosition);
        var spawnColor = new Color(.8f, .8f, .85f, .7f);
        DrawLine(spawn - new Vector2(5, 0), spawn + new Vector2(5, 0), spawnColor);
        DrawLine(spawn - new Vector2(0, 5), spawn + new Vector2(0, 5), spawnColor);

        if (_world == null) return;
        var index = 0;
        foreach (var player in _world.Participants)
        {
            var ship = player.ControlledShip;
            if (ship != null && GodotObject.IsInstanceValid(ship))
            {
                var local = ReferenceEquals(player, _world.LocalParticipant);
                var point = projection.Project(ship.Position);
                var color = PlayerColor(player.ControllingPeerId, local);
                DrawCircle(point, local ? 7 : 5, color, false, 1.5f, true);
                DrawCircle(point, 2, color);
                if (index < MarkerLabels.Length)
                    DrawString(ThemeDB.FallbackFont, point + new Vector2(8, -5), MarkerLabels[index], fontSize: 12, modulate: color);
            }
            index++;
        }
    }
}
