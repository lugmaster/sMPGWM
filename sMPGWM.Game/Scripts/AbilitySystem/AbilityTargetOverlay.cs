using Godot;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.AbilitySystem;

internal partial class AbilityTargetOverlay : Node2D
{
    private readonly GameWorld _world;
    private readonly ShipController _caster;
    private readonly AbilityTargetPreview _aim;
    private readonly TeleportPlacement? _placement;
    private ShipController? _hovered;
    private Vector2 _centre;
    private bool _pointing;
    private bool _valid;

    internal AbilityTargetOverlay(GameWorld world, ShipController caster, AbilityTargetPreview aim)
    {
        _world = world;
        _caster = caster;
        _aim = aim;
        if (aim.Plan.Effect is TeleportEffect)
        {
            _placement = new(caster);
            AddChild(_placement);
        }
        ZIndex = 20;
        TopLevel = true;
    }

    internal CursorKind UpdatePointer(ShipController? hovered, Vector2 point, long tick)
    {
        var cursor = _aim.CursorFor(_caster, hovered, point, tick);
        if (cursor != CursorKind.Disabled && _placement != null && !_placement.Preview(_world, _caster, point, tick))
            cursor = CursorKind.Disabled;
        _pointing = true;
        _valid = cursor != CursorKind.Disabled;
        _hovered = _aim.UsesDestination ? null : hovered;
        var carrier = _valid && _aim.Radius > 0 ? _hovered : null;
        _centre = carrier?.DisplayedPosition ?? point;
        if (_placement == null)
            foreach (var ship in _world.Ships)
                ship.ShipPresentation.SetHovered((!_aim.UsesDestination || _valid) &&
                    _aim.Highlights(_caster, ship, carrier, _centre, tick));
        QueueRedraw();
        return cursor;
    }

    internal void ClearPointer()
    {
        if (_pointing)
        {
            foreach (var ship in _world.Ships) ship.ShipPresentation.SetHovered(false);
            _pointing = false;
            _hovered = null;
        }
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (!IsInstanceValid(_caster) || !_caster.IsInsideTree()) return;
        if (_aim.Range > 0)
            DrawArc(_caster.GlobalPosition, _aim.Range, 0, Mathf.Tau, 97, SensorPalette.Range, 1, true);
        if (!_pointing) return;
        var tint = _valid ? new Color(.58f, 1, .7f, .82f) : new Color(1, .42f, .32f, .8f);
        var fill = new Color(tint, .16f);
        if (_aim.Radius > 0)
        {
            DrawCircle(_centre, _aim.Radius, fill);
            DrawArc(_centre, _aim.Radius, 0, Mathf.Tau, 97, tint, 1.5f, true);
            return;
        }
        var jump = _aim.Plan.Effect is TeleportEffect;
        var ship = jump ? _caster : _hovered;
        if (!IsInstanceValid(ship) || !ship!.IsInsideTree() || !jump && !_valid) return;
        var transform = jump ? ship.GlobalTransform : ship.ShipPresentation.Visuals.GlobalTransform;
        if (jump) transform.Origin = _centre;
        DrawSetTransformMatrix(transform * ship.CollisionPolygon.Transform);
        var hull = ShipPreparation.Get(ship.Definition.Presentation).Collider;
        DrawColoredPolygon(hull, fill);
        if (!jump) return;
        DrawPolyline(hull, tint, 1.5f, true);
        DrawLine(hull[^1], hull[0], tint, 1.5f, true);
    }
}
