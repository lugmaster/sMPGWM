using System;
using System.Globalization;
using Godot;
using sMPGWM.Scripts.SensorSystem;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

public partial class RadarControl : Control
{
    private ShipSensorController? _sensors;
    private Label _coordinates = null!;
    private Label _distance = null!;
    private double _readoutTime;
    private readonly Vector2[] _stationDiamond = new Vector2[5];
    private readonly Vector2[] _fieldPoints = new Vector2[RadarFieldGeometry.Capacity];
    public void Bind(ShipSensorController? sensors) { _sensors = sensors; _readoutTime = 0; QueueRedraw(); }
    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _coordinates = new Label { MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Center };
        _distance = new Label { Name = "TargetReadout", MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Center };
        AddChild(_coordinates); AddChild(_distance);
    }
    public override void _Process(double delta)
    {
        QueueRedraw();
        _readoutTime -= delta;
        if (_readoutTime > 0) return;
        _readoutTime = .1;
        _coordinates.Position = new(0, Size.Y - 24); _coordinates.Size = new(Size.X, 24);
        _distance.Position = new(0, Size.Y - 48); _distance.Size = new(Size.X, 24);
        var owner = _sensors?.Observer;
        SetText(_coordinates, owner == null ? "" : string.Create(CultureInfo.InvariantCulture, $"X {owner.GlobalPosition.X:F2}  Y {owner.GlobalPosition.Y:F2}"));
        var readout = "";
        if (owner != null)
        {
            if (_sensors!.Range < 0) readout = "No radar scanner equipped";
            else if (!owner.ShipRuntime.IsAlive) readout = "Radar scanner offline: ship destroyed";
            else if (owner.ShipRuntime.EnergyDepleted) readout = "Radar scanner offline: no power";
            else if (!owner.ShipRuntime.PoweredSystemsAvailable) readout = "Radar scanner offline: disrupted";
            else if (_sensors.SelectedTarget is { } target)
                readout = string.Create(CultureInfo.InvariantCulture, $"Target {owner.DisplayedPosition.DistanceTo(target.Position):F2}");
        }
        SetText(_distance, readout);
    }
    private static void SetText(Label label, string text) { if (label.Text != text) label.Text = text; }
    public override void _Draw()
    {
        var radius = Math.Max(1, Math.Min(Size.X, Size.Y - 48) * .5f - 6);
        var center = new Vector2(Size.X * .5f, (Size.Y - 48) * .5f);
        DrawCircle(center, radius, new Color(.025f, .05f, .08f, .85f));
        DrawFields(center, radius);
        DrawArc(center, radius, 0, Mathf.Tau, 64, new Color(.35f, .5f, .6f), 1, true);
        DrawLine(center + new Vector2(-4, 0), center + new Vector2(4, 0), Colors.White);
        DrawLine(center + new Vector2(0, -4), center + new Vector2(0, 4), Colors.White);
        if (_sensors?.Observer is not { } observer || !_sensors.IsAvailable) return;
        var stations = _sensors.World.SpaceStations;
        for (var stationIndex = 0; stationIndex < stations.Count; stationIndex++)
        {
            var station = stations[stationIndex];
            if (!_sensors.World.IsSelectableSpaceStation(station)) continue;
            var offset = station.Position - observer.DisplayedPosition;
            var distance = (double)offset.X * offset.X + (double)offset.Y * offset.Y;
            if (distance > _sensors.Range * _sensors.Range) continue;
            var length = Math.Sqrt(distance);
            var scale = length > 0 && _sensors.Range > 0
                ? Math.Min(Math.Max(0, radius - 4), length / _sensors.Range * radius) / length : 0;
            var point = center + offset * (float)scale;
            WriteStationDiamond(point, 3);
            var color = SensorPalette.StationColor(observer.ShipRuntime.FactionId, station.Definition.FactionId);
            DrawColoredPolygon(_stationDiamond.AsSpan(0, 4), color, ReadOnlySpan<Vector2>.Empty, null);
            if (ReferenceEquals(station, _sensors.SelectedTarget?.Station))
            {
                WriteStationDiamond(point, 6);
                DrawPolyline(_stationDiamond, color, 1, true);
            }
        }
        foreach (var sample in _sensors.CloakPings)
        {
            var offset = sample - observer.DisplayedPosition;
            var point = center + offset * (float)(Math.Max(0, radius - 4) / Math.Max(1, _sensors.Range));
            DrawCircle(point, 3, ShipRelationPalette.Hostile, false, 1, true);
        }
        for (var i = 0; i < _sensors.ContactCount; i++)
        {
            var target = _sensors.GetContact(i);
            if (!GodotObject.IsInstanceValid(target) || target.IsQueuedForDeletion() || !target.IsInsideTree()) continue;
            var position = target.DisplayedPosition;
            var origin = observer.DisplayedPosition;
            var x = (double)position.X - origin.X;
            var y = (double)position.Y - origin.Y;
            var length = Math.Sqrt(x * x + y * y);
            var scale = length > 0 && _sensors.Range > 0
                ? Math.Min(Math.Max(0, radius - 4), length / _sensors.Range * radius) / length : 0;
            x *= scale; y *= scale;
            var plotted = new Vector2((float)x, (float)y);
            var color = ShipRelationPalette.For(observer.ShipRuntime.RelationTo(target.ShipRuntime));
            DrawRect(new Rect2(center + plotted - new Vector2(2, 2), new Vector2(4, 4)), color);
            if (ReferenceEquals(target, _sensors.SelectedTarget?.Ship))
                DrawRect(new Rect2(center + plotted - new Vector2(5, 5), new Vector2(10, 10)), color, false);
        }
    }

    private void WriteStationDiamond(Vector2 center, float extent)
    {
        _stationDiamond[0] = center + new Vector2(0, -extent);
        _stationDiamond[1] = center + new Vector2(extent, 0);
        _stationDiamond[2] = center + new Vector2(0, extent);
        _stationDiamond[3] = center + new Vector2(-extent, 0);
        _stationDiamond[4] = _stationDiamond[0];
    }

    private void DrawFields(Vector2 center, float radius)
    {
        if (_sensors?.Observer is not { } observer || !_sensors.IsAvailable || _sensors.Range <= 0 ||
            _sensors.World.AsteroidFieldDescriptors.Count == 0) return;
        var origin = observer.DisplayedPosition;
        var scale = radius / _sensors.Range;
        for (var i = 0; i < _sensors.World.AsteroidFieldDescriptors.Count; i++)
        {
            var field = _sensors.World.AsteroidFieldDescriptors[i];
            var fieldRadius = field.Radius;
            var x = (double)field.Center.X - origin.X;
            var y = (double)field.Center.Y - origin.Y;
            var reach = _sensors.Range + fieldRadius;
            if (x * x + y * y >= reach * reach) continue;
            var plotted = center + new Vector2((float)(x * scale), (float)(y * scale));
            var count = RadarFieldGeometry.IntersectDiscs(center, radius, plotted, fieldRadius * scale, _fieldPoints);
            if (count >= 3) DrawColoredPolygon(_fieldPoints.AsSpan(0, count), SensorPalette.AsteroidField, ReadOnlySpan<Vector2>.Empty, null);
        }
    }
}
