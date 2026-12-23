using Godot;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.AbilitySystem;

internal partial class AbilityTargetOverlay : Node2D
{
    private readonly GameWorld _world;
    private readonly ShipController _caster;
    internal AbilityTargetPreview? Aim { get; }
    internal MiningLaserItemDefinition? MiningLaser { get; private init; }
    private Material? _miningHover;
    private readonly TeleportPlacement? _placement;
    private ShipController? _hovered;
    private Vector2 _centre;
    private bool _pointing;
    private bool _valid;

    private AbilityTargetOverlay(GameWorld world, ShipController caster)
    {
        _world = world;
        _caster = caster;
        ZIndex = 20;
        TopLevel = true;
    }

    internal static AbilityTargetOverlay ForMining(GameWorld world, ShipController caster, MiningLaserItemDefinition laser) =>
        new(world, caster) { MiningLaser = laser, _miningHover = caster.ShipPresentation.Sprite.Material };

    internal AbilityTargetOverlay(GameWorld world, ShipController caster, AbilityTargetPreview aim) : this(world, caster)
    {
        Aim = aim;
        if (aim.Plan.Effect is TeleportEffect)
        {
            _placement = new(caster);
            AddChild(_placement);
        }
    }

    internal CursorKind UpdatePointer(ShipController? hovered, Vector2 point, long tick)
    {
        if (Aim == null)
        {
            _world.SetAsteroidHover(_world.PickAsteroid(point), _miningHover);
            QueueRedraw();
            return _caster.IsStationaryForMining ? CursorKind.LightBlueCrosshair : CursorKind.Disabled;
        }
        var cursor = Aim.CursorFor(_caster, hovered, point, tick);
        if (cursor != CursorKind.Disabled && _placement != null && !_placement.Preview(_world, _caster, point, tick))
            cursor = CursorKind.Disabled;
        _pointing = true;
        _valid = cursor != CursorKind.Disabled;
        _hovered = Aim.UsesDestination ? null : hovered;
        var carrier = _valid && Aim.Radius > 0 ? _hovered : null;
        _centre = carrier?.DisplayedPosition ?? point;
        if (_placement == null)
            foreach (var ship in _world.Ships)
                ship.ShipPresentation.SetHovered((!Aim.UsesDestination || _valid) &&
                    Aim.Highlights(_caster, ship, carrier, _centre, tick));
        QueueRedraw();
        return cursor;
    }

    internal void ClearPointer()
    {
        if (MiningLaser != null) _world.SetAsteroidHover(null, null);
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
        if (MiningLaser is { } laser)
        {
            var origin = _caster.GlobalTransform * _caster.ShipRuntime.ToolFixturePoint;
            DrawArc(origin, (float)laser.Range, 0, Mathf.Tau, 97, new Color(laser.Presentation.MiningColor, .65f), 1, true);
            return;
        }
        if (Aim!.Range > 0)
            DrawArc(_caster.GlobalPosition, Aim.Range, 0, Mathf.Tau, 97, SensorPalette.Range, 1, true);
        if (!_pointing) return;
        var tint = _valid ? new Color(.58f, 1, .7f, .82f) : new Color(1, .42f, .32f, .8f);
        var fill = new Color(tint, .16f);
        if (Aim.Radius > 0)
        {
            DrawCircle(_centre, Aim.Radius, fill);
            DrawArc(_centre, Aim.Radius, 0, Mathf.Tau, 97, tint, 1.5f, true);
            return;
        }
        var jump = Aim.Plan.Effect is TeleportEffect;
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
