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
    private UniverseManifest? _shownUniverse;
    private Rect2 _overviewBounds;
    private Vector2 _center;
    private float _zoom = 1;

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
    }

    public override void _GuiInput(InputEvent @event)
    {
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
        QueueRedraw();
    }

    private bool TryGetProjection(out UniverseMapProjection projection)
    {
        projection = default;
        if (_world?.Universe is not { } universe || Size.X <= 36 || Size.Y <= 36) return false;
        if (!ReferenceEquals(_shownUniverse, universe))
        {
            _shownUniverse = universe;
            _zoom = 1;
        }
        if (_zoom == 1)
        {
            _overviewBounds = new Rect2(Vector2.Zero, universe.Bounds);
            foreach (var player in _world.Participants)
            {
                var ship = player.ControlledShip;
                if (ship != null && GodotObject.IsInstanceValid(ship)) _overviewBounds = _overviewBounds.Expand(ship.Position);
            }
        }
        projection = new UniverseMapProjection(_overviewBounds, Size, 18);
        if (_zoom > 1) projection = projection.Zoomed(_zoom, _center, Size * .5f);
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
        var universe = _world!.Universe!;
        var topLeft = projection.Project(Vector2.Zero);
        DrawRect(new Rect2(topLeft, universe.Bounds * projection.Scale), new Color(.15f, .2f, .3f), false);
        foreach (var body in universe.Bodies)
        {
            var color = body.Role switch
            {
                UniverseBodyRole.Sun => SunColor,
                UniverseBodyRole.Planet => PlanetColor,
                _ => MoonColor
            };
            var minimum = body.Role == UniverseBodyRole.Sun ? 3 : body.Role == UniverseBodyRole.Planet ? 2 : 1;
            DrawCircle(projection.Project(body.Position), Math.Max(minimum, body.CoreRadius * projection.Scale), color);
        }
        var spawn = projection.Project(universe.SpawnPosition);
        var spawnColor = new Color(.8f, .8f, .85f, .7f);
        DrawLine(spawn - new Vector2(5, 0), spawn + new Vector2(5, 0), spawnColor);
        DrawLine(spawn - new Vector2(0, 5), spawn + new Vector2(0, 5), spawnColor);

        var index = 0;
        foreach (var player in _world.Participants)
        {
            var ship = player.ControlledShip;
            if (ship != null && GodotObject.IsInstanceValid(ship))
            {
                var local = ReferenceEquals(player, _world.LocalPlayer?.PlayerSession);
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
