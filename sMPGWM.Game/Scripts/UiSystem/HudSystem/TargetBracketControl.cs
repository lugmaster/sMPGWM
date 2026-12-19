using Godot;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

public partial class TargetBracketControl : Control
{
    public ShipSensorController? ShipSensorController { get; set; }
    private readonly Vector2[] _corners = new Vector2[4];
    private readonly Vector2[] _bracketSegments = new Vector2[16];
    private readonly Vector2[] _triangle = new Vector2[3];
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
        if (sensors?.Observer is not { } observer) return;
        var viewport = new Rect2(Vector2.Zero, Size);
        var screenToHud = GetScreenTransform().AffineInverse();
        var worldToHud = screenToHud * observer.GetScreenTransform() * observer.GlobalTransform.AffineInverse();
        var selected = sensors.SelectedTarget?.Ship;
        foreach (var ship in sensors.World.Ships)
        {
            if (ReferenceEquals(ship, observer) || ReferenceEquals(ship, selected)) continue;
            DrawShipMarker(observer, ship, viewport, worldToHud, false);
        }
        if (!sensors.IsAvailable) return;
        if (selected != null) DrawShipMarker(observer, selected, viewport, worldToHud, true);
        if (sensors.Waypoint is { } waypoint)
        {
            var point = worldToHud * waypoint.Position;
            if (point.IsFinite() && !viewport.HasPoint(point))
                DrawIndicator(point, viewport.Grow(-18), SensorPalette.Waypoint, true);
        }

        if (sensors.SelectedTarget?.Station is { } station && sensors.World.IsSelectableSpaceStation(station) &&
            sensors.World.StationAssets is { } stationAssets)
        {
            var stationSize = stationAssets.Get(station.DefinitionIndex).Texture.GetSize();
            var stationTransform = worldToHud * new Transform2D(0, station.Position);
            var bounds = TargetIndicatorGeometry.ProjectBounds(new Rect2(-stationSize * .5f, stationSize).Grow(4), stationTransform, _corners);
            var color = SensorPalette.StationColor(observer.ShipRuntime.FactionId, station.Definition.FactionId);
            if (viewport.Intersects(bounds, true)) DrawBrackets(color);
            else DrawIndicator(worldToHud * station.Position, viewport, color, true);
            if (station.Definition.HasHubs)
            {
                for (var point = 0; point < _rangePoints.Length; point++)
                    _rangePoints[point] = stationTransform * RangeCircle[point];
                DrawPolyline(_rangePoints, new Color(.55f, .55f, .55f, .65f), 1);
            }
        }

        var docking = observer.Docking;
        if (docking.HasPermission && !docking.IsDocked &&
            sensors.World.TryGetSpaceStation(docking.StationId, out var assignedStation) &&
            !assignedStation.Runtime.Destroyed && docking.HubIndex < assignedStation.Definition.Presentation.HubPoints.Count)
        {
            var point = worldToHud * assignedStation.GetHubPosition(docking.HubIndex);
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

    private void DrawShipMarker(ShipController observer, ShipController ship, Rect2 viewport, Transform2D worldToHud, bool selected)
    {
        if (!IsInstanceValid(ship) || ship.IsQueuedForDeletion() || !ship.IsVisibleInTree() ||
            !ship.ShipRuntime.IsAlive || !ship.ShipRuntime.IsVisibleTo(observer.ShipRuntime)) return;

        var sprite = ship.ShipPresentation.Sprite;
        var transform = worldToHud * sprite.GlobalTransform;
        var rect = sprite.GetRect();
        var relation = observer.ShipRuntime.RelationTo(ship.ShipRuntime);
        var color = ShipRelationPalette.For(relation);
        if (!viewport.Intersects(transform * rect, true))
        {
            if (ShipSensorController.CanScan(observer, ship.GlobalPosition))
                DrawIndicator(transform.Origin, viewport, color, selected);
            return;
        }
        var width = TargetIndicatorGeometry.ShipBracketWidth(relation, selected);
        if (width == 0) return;
        var bounds = TargetIndicatorGeometry.ProjectBounds(rect.Grow(4), transform, _corners);
        DrawBrackets(color, width);
        if (SensorPalette.RankIcon(ship.Definition.Enemy) is { } icon)
            DrawTextureRect(icon, TargetIndicatorGeometry.RankIconRect(bounds, _corners), false);
    }

    private void DrawIndicator(Vector2 target, Rect2 viewport, Color color, bool selected)
    {
        TargetIndicatorGeometry.WriteTriangle(target, viewport, selected, _triangle);
        DrawColoredPolygon(_triangle, color);
    }

    private void DrawBrackets(Color color, float width = 2)
    {
        for (var i = 0; i < 4; i++)
        {
            var corner = _corners[i];
            var next = _corners[(i + 1) % 4] - corner;
            var previous = _corners[(i + 3) % 4] - corner;
            var start = i * 4;
            _bracketSegments[start] = _bracketSegments[start + 2] = corner;
            _bracketSegments[start + 1] = corner + (next * .25f).LimitLength(12);
            _bracketSegments[start + 3] = corner + (previous * .25f).LimitLength(12);
        }
        DrawMultiline(_bracketSegments, color, width, true);
    }
}
