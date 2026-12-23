using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

public partial class TargetBracketControl : Control
{
    public ShipSensorController? ShipSensorController { get; set; }
    private readonly Vector2[] _corners = new Vector2[4];
    private readonly Vector2[] _selectionBorder = new Vector2[5];
    private readonly Vector2[] _bracketSegments = new Vector2[16];
    private readonly Vector2[] _triangle = new Vector2[3];
    private static readonly Vector2[] RangeCircle = CreateRangeCircle();
    private readonly Vector2[] _rangePoints = new Vector2[RangeCircle.Length];
    private readonly WeaponRange[] _weaponRanges = new WeaponRange[WeaponRange.Capacity];
    private static readonly Vector2 CrosshairSize = new(13, 13);
    private readonly Texture2D _crosshair = CursorTextureProvider.LoadCrosshair();
    private readonly Vector2[] _crosshairPoints = new Vector2[WeaponSlotPolicy.MaxSlots];

    private static Vector2[] CreateRangeCircle()
    {
        var points = new Vector2[97];
        for (var i = 0; i < points.Length - 1; i++)
            points[i] = Vector2.FromAngle(Mathf.Tau * i / (points.Length - 1));
        points[^1] = points[0];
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
        if (RangeSettings.Current.ShowPlayerWeaponRange)
            DrawWeaponRanges(WeaponRange.Write(observer, _weaponRanges), worldToHud, viewport, SensorPalette.Range);
        if (RangeSettings.Current.ShowPlayerRadarRange && sensors.IsAvailable && sensors.Range > 0)
            DrawRange(observer.GlobalPosition, (float)sensors.Range, worldToHud, viewport, SensorPalette.RadarRange);
        if (RangeSettings.EnemyWeapons == EnemyRangeMode.All)
        {
            var stations = sensors.World.SpaceStations;
            for (var i = 0; i < stations.Count; i++)
                DrawStationWeapons(observer, stations[i], worldToHud, viewport);
        }
        var selection = sensors.IsAvailable ? sensors.SelectedTarget : null;
        var selected = selection?.Ship;
        foreach (var ship in sensors.World.Ships)
        {
            if (ReferenceEquals(ship, observer) || ReferenceEquals(ship, selected)) continue;
            DrawShipMarker(observer, ship, viewport, worldToHud, false);
        }
        if (selected != null) DrawShipMarker(observer, selected, viewport, worldToHud, true);
        DrawWeaponCrosshairs(observer, worldToHud, viewport,
            selection?.IsHostileTo(observer.ShipRuntime) == true ? selection.Position : null);
        if (!sensors.IsAvailable) return;
        if (sensors.Waypoint is { } waypoint)
        {
            var point = worldToHud * waypoint.Position;
            if (point.IsFinite() && !viewport.HasPoint(point))
                DrawIndicator(point, viewport.Grow(-18), SensorPalette.Waypoint, true);
        }

        if (sensors.SelectedTarget?.Station is { } station && sensors.World.IsSelectableSpaceStation(station) &&
            sensors.World.StationAssets is { } stationAssets)
        {
            if (RangeSettings.EnemyWeapons == EnemyRangeMode.SelectedOnly)
                DrawStationWeapons(observer, station, worldToHud, viewport);
            var stationSize = stationAssets.Get(station.DefinitionIndex).Texture.GetSize();
            var stationTransform = worldToHud * new Transform2D(0, station.Position);
            var bounds = TargetIndicatorGeometry.ProjectBounds(new Rect2(-stationSize * .5f, stationSize).Grow(4), stationTransform, _corners);
            var color = SensorPalette.StationColor(observer.ShipRuntime.FactionId, station.Definition.FactionId);
            if (!viewport.Intersects(bounds, true)) DrawIndicator(worldToHud * station.Position, viewport, color, true);
            else if (ShipRuntime.RelationBetween(observer.ShipRuntime.FactionId, station.Definition.FactionId) == ShipRelation.Hostile)
                DrawHostileSelection();
            else DrawBrackets(color);
            if (station.Definition.HasHubs)
                DrawRange(station.Position, StationDockingRules.CommunicationsRadius, worldToHud, viewport, SensorPalette.Range);
        }

        var docking = observer.Docking;
        if (docking.HasPermission && !docking.IsDocked &&
            sensors.World.TryGetSpaceStation(docking.StationId, out var assignedStation) &&
            !assignedStation.Runtime.Destroyed && docking.HubIndex < assignedStation.Definition.Presentation.HubPoints.Count)
        {
            var hub = assignedStation.GetHubPosition(docking.HubIndex);
            var point = worldToHud * hub;
            if (StationHubIndicatorGeometry.WriteTriangle(point, viewport, _triangle))
            {
                DrawColoredPolygon(_triangle, SensorPalette.StationHub);
                DrawRange(hub, StationDockingRules.LandingRadius, worldToHud, viewport, SensorPalette.StationHub);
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

    private void DrawRange(Vector2 position, float radius, Transform2D worldToHud, Rect2 viewport, Color color)
    {
        var center = worldToHud * position;
        var extent = (worldToHud.X.Abs() + worldToHud.Y.Abs()) * radius;
        if (!viewport.Intersects(new Rect2(center - extent, extent * 2), true)) return;
        var transform = new Transform2D(worldToHud.X * radius, worldToHud.Y * radius, center);
        for (var i = 0; i < _rangePoints.Length; i++)
            _rangePoints[i] = transform * RangeCircle[i];
        DrawPolyline(_rangePoints, color, 1, true);
    }

    private void DrawWeaponRanges(int count, Transform2D worldToHud, Rect2 viewport, Color color)
    {
        for (var i = 0; i < count; i++)
            DrawRange(_weaponRanges[i].Center, _weaponRanges[i].Radius, worldToHud, viewport, color);
    }

    private void DrawWeaponCrosshairs(ShipController observer, Transform2D worldToHud, Rect2 viewport, Vector2? hostilePosition)
    {
        var count = WeaponRange.WriteCrosshairs(observer, _crosshairPoints, hostilePosition);
        for (var i = 0; i < count; i++)
        {
            var center = worldToHud * _crosshairPoints[i];
            var rect = new Rect2((center - CrosshairSize * .5f).Round(), CrosshairSize);
            if (viewport.Intersects(rect)) DrawTextureRect(_crosshair, rect, false, Colors.Lime);
        }
    }

    private void DrawStationWeapons(ShipController observer, SpaceStationInstance station, Transform2D worldToHud, Rect2 viewport)
    {
        if (!station.Active || station.Runtime.Destroyed || station.Turrets == null ||
            ShipRuntime.RelationBetween(observer.ShipRuntime.FactionId, station.Definition.FactionId) != ShipRelation.Hostile) return;
        DrawWeaponRanges(WeaponRange.Write(station, _weaponRanges), worldToHud, viewport, SensorPalette.HostileRange);
    }

    private static bool ShowRange(EnemyRangeMode mode, bool selected) =>
        mode == EnemyRangeMode.All || selected && mode == EnemyRangeMode.SelectedOnly;

    private void DrawShipMarker(ShipController observer, ShipController ship, Rect2 viewport, Transform2D worldToHud, bool selected)
    {
        if (!IsInstanceValid(ship) || ship.IsQueuedForDeletion() || !ship.IsVisibleInTree() ||
            !ship.ShipRuntime.IsAlive || !ship.ShipRuntime.IsVisibleTo(observer.ShipRuntime)) return;

        var sprite = ship.ShipPresentation.Sprite;
        var transform = worldToHud * sprite.GlobalTransform;
        var rect = sprite.GetRect();
        var relation = observer.ShipRuntime.RelationTo(ship.ShipRuntime);
        if (relation == ShipRelation.Hostile)
        {
            if (ship.Definition.Enemy is { } enemy)
            {
                if (ShowRange(RangeSettings.EnemyEngagement, selected))
                    DrawRange(ship.DisplayedPosition, enemy.EngagementRange, worldToHud, viewport, SensorPalette.HostileEngagementRange);
                if (ShowRange(RangeSettings.EnemyRetreat, selected))
                    DrawRange(ship.DisplayedPosition, enemy.RetreatRange, worldToHud, viewport, SensorPalette.HostileRetreatRange);
            }
            if (ShowRange(RangeSettings.EnemyWeapons, selected))
                DrawWeaponRanges(WeaponRange.Write(ship, _weaponRanges), worldToHud, viewport, SensorPalette.HostileRange);
        }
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
        if (selected && relation == ShipRelation.Hostile) DrawHostileSelection();
        else DrawBrackets(color, width);
        if (SensorPalette.RankIcon(ship.Definition.Enemy) is { } icon)
            DrawTextureRect(icon, TargetIndicatorGeometry.RankIconRect(bounds, _corners), false);
    }

    private void DrawIndicator(Vector2 target, Rect2 viewport, Color color, bool selected)
    {
        TargetIndicatorGeometry.WriteTriangle(target, viewport, selected, _triangle);
        DrawColoredPolygon(_triangle, color);
    }

    private void DrawHostileSelection()
    {
        _corners.CopyTo(_selectionBorder, 0);
        _selectionBorder[^1] = _corners[0];
        DrawPolyline(_selectionBorder, ShipRelationPalette.Hostile, 2, true);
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
