using Godot;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.AbilitySystem;

internal partial class TeleportPreview : Node2D
{
    private readonly ShipController _ship;
    private readonly float _range, _radius;
    private readonly Vector2[] _outline;
    private readonly Vector2[] _projected;

    internal TeleportPreview(ShipController ship, float range, float radius = 0)
    {
        _ship = ship;
        _range = range;
        _radius = radius;
        _outline = radius > 0 ? [] : ShipPreparation.Get(ship.Definition.Presentation).Collider;
        _projected = _outline.Length == 0 ? [] : new Vector2[_outline.Length + 1];
        ZIndex = 20;
        TopLevel = true;
    }

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        if (!GodotObject.IsInstanceValid(_ship) || !_ship.IsInsideTree()) return;
        var origin = ToLocal(_ship.GlobalPosition);
        var point = GetLocalMousePosition();
        var tint = point.DistanceSquaredTo(origin) <= _range * _range
            ? new Color(0.35f, 0.96f, 1f) : new Color(1f, 0.42f, 0.32f);
        DrawArc(origin, _range, 0, Mathf.Tau, 128, new Color(0.35f, 0.9f, 1, 0.75f), 1.5f, true);
        if (_radius > 0)
        {
            DrawArc(point, _radius, 0, Mathf.Tau, 96, tint, 2, true);
            return;
        }
        var transform = _ship.GlobalTransform;
        transform.Origin = point;
        transform *= _ship.CollisionPolygon.Transform;
        for (var i = 0; i < _outline.Length; i++) _projected[i] = transform * _outline[i];
        _projected[^1] = _projected[0];
        DrawPolyline(_projected, tint, 2, true);
    }
}
