using Godot;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

public partial class TargetBracketControl : Control
{
    public ShipSensorController? ShipSensorController { get; set; }
    private readonly Vector2[] _corners = new Vector2[4];
    private readonly Vector2[] _triangle = new Vector2[3];
    private readonly ShipController?[] _ships = new ShipController?[WorldTopology.MaxEntities];
    private readonly Sprite2D?[] _sprites = new Sprite2D?[WorldTopology.MaxEntities];
    private int _cachedCount;
    private static readonly Vector2[] RangeCircle = CreateRangeCircle();
    private readonly Vector2[] _rangePoints = new Vector2[97];

    private static Vector2[] CreateRangeCircle()
    {
        var points = new Vector2[97];
        for (var i = 0; i < points.Length; i++)
            points[i] = Vector2.FromAngle(Mathf.Tau * i / 96) * StationDockingRules.CommunicationsRadius;
        return points;
    }

    public override void _Ready() { MouseFilter = MouseFilterEnum.Ignore; ClipContents = true; }
    public override void _Process(double delta) => QueueRedraw();
    public override void _Draw()
    {
        var sensors = ShipSensorController;
        var count = sensors?.IsAvailable == true ? sensors.ContactCount : 0;
        for (var i = count; i < _cachedCount; i++) { _ships[i] = null; _sprites[i] = null; }
        _cachedCount = count;
        if (sensors?.Observer is not { } observer || !sensors.IsAvailable) return;
        var viewport = new Rect2(Vector2.Zero, Size);
        var screenToHud = GetScreenTransform().AffineInverse();
        var worldToHud = screenToHud * observer.GetScreenTransform() * observer.GlobalTransform.AffineInverse();
        if (sensors.Waypoint is { } waypoint)
        {
            var point = worldToHud * waypoint.Position;
            if (point.IsFinite() && !viewport.HasPoint(point))
                DrawIndicator(point, viewport.Grow(-18), SensorPalette.Waypoint, true);
        }
        for (var i = 0; i < count; i++)
        {
            var ship = sensors.GetContact(i);
            if (!GodotObject.IsInstanceValid(ship) || ship.IsQueuedForDeletion() || !ship.IsInsideTree()) continue;
            if (!ReferenceEquals(_ships[i], ship))
            {
                _ships[i] = ship;
                _sprites[i] = ship.GetNodeOrNull<Sprite2D>("ShipVisuals/Sprite2D");
            }
            if (_sprites[i] is not { } sprite) continue;
            var selected = ReferenceEquals(sensors.SelectedTarget?.Ship, ship);
            var color = selected ? ShipRelationPalette.For(observer.ShipRuntime.IsAllyOf(ship.ShipRuntime)) : SensorPalette.Contact;
            var transform = screenToHud * sprite.GetScreenTransform();
            var bounds = TargetIndicatorGeometry.ProjectBounds(sprite.GetRect().Grow(4), transform, _corners);
            if (!viewport.Intersects(bounds, true)) DrawIndicator(worldToHud * ship.DisplayedPosition, viewport, color, selected);
            else if (selected) DrawBrackets(color);
        }

        if (sensors.SelectedTarget?.Station is { } station && sensors.World.IsSelectableSpaceStation(station) &&
            sensors.World.StationAssets is { } stationAssets)
        {
            var stationSize = stationAssets.Get(station.DefinitionIndex).Texture.GetSize();
            var stationTransform = worldToHud * new Transform2D(0, station.Position);
            var bounds = TargetIndicatorGeometry.ProjectBounds(new Rect2(-stationSize * .5f, stationSize).Grow(4), stationTransform, _corners);
            if (viewport.Intersects(bounds, true)) DrawBrackets(SensorPalette.Station);
            else DrawIndicator(worldToHud * station.Position, viewport, SensorPalette.Station, true);
            for (var point = 0; point < _rangePoints.Length; point++)
                _rangePoints[point] = stationTransform * RangeCircle[point];
            DrawPolyline(_rangePoints, new Color(.55f, .55f, .55f, .65f), 1);
        }

        var docking = observer.Docking;
        if (docking.HasPermission && !docking.IsDocked &&
            sensors.World.TryGetSpaceStation(docking.StationId, out var assignedStation) &&
            !assignedStation.Runtime.Destroyed && docking.HubIndex < assignedStation.Definition.HubPoints.Count)
        {
            var point = worldToHud * (assignedStation.Position + assignedStation.Definition.HubPoints[docking.HubIndex]);
            if (StationHubIndicatorGeometry.WriteTriangle(point, viewport, _triangle))
            {
                DrawColoredPolygon(_triangle, SensorPalette.StationHub);
                DrawArc(point, 12, 0, Mathf.Tau, 24, SensorPalette.StationHub, 1);
            }
            else DrawIndicator(point, viewport.Grow(-18), SensorPalette.StationHub, true);
        }

        if (sensors.SelectedTarget?.Asteroid is not { } asteroid || sensors.World.AsteroidAssets is not { } assets) return;
        var size = assets.Appearances[asteroid.AppearanceIndex].Texture.GetSize();
        var asteroidTransform = worldToHud * new Transform2D(asteroid.Rotation, asteroid.Position);
        var asteroidBounds = TargetIndicatorGeometry.ProjectBounds(new Rect2(-size * .5f, size).Grow(4), asteroidTransform, _corners);
        if (!viewport.Intersects(asteroidBounds, true)) DrawIndicator(worldToHud * asteroid.Position, viewport, SensorPalette.Asteroid, true);
        else DrawBrackets(SensorPalette.Asteroid);
    }

    private void DrawIndicator(Vector2 target, Rect2 viewport, Color color, bool selected)
    {
        TargetIndicatorGeometry.WriteTriangle(target, viewport, selected ? 13 : 9, _triangle);
        DrawColoredPolygon(_triangle, color);
    }

    private void DrawBrackets(Color color)
    {
        for (var i = 0; i < 4; i++)
        {
            var corner = _corners[i];
            var next = _corners[(i + 1) % 4] - corner;
            var previous = _corners[(i + 3) % 4] - corner;
            DrawLine(corner, corner + next.Normalized() * Mathf.Min(12, next.Length() * .25f), color, 2, true);
            DrawLine(corner, corner + previous.Normalized() * Mathf.Min(12, previous.Length() * .25f), color, 2, true);
        }
    }
}
