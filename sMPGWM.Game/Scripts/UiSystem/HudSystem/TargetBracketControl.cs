using Godot;
using sMPGWM.Scripts.SensorSystem;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

public partial class TargetBracketControl : Control
{
    public ShipSensorController? ShipSensorController { get; set; }
    private readonly Vector2[] _corners = new Vector2[4];
    private ShipSystem.ShipController? _ship;
    private Sprite2D? _sprite;
    public override void _Ready() { MouseFilter = MouseFilterEnum.Ignore; ClipContents = true; }
    public override void _Process(double delta) => QueueRedraw();
    public override void _Draw()
    {
        if (ShipSensorController?.SelectedTarget is not { } ship || ShipSensorController.Observer is not { } observer)
        {
            _ship = null; _sprite = null;
            return;
        }
        if (!ReferenceEquals(ship, _ship))
        {
            _ship = ship;
            _sprite = ship.GetNodeOrNull<Sprite2D>("ShipVisuals/Sprite2D");
        }
        if (_sprite is not { } sprite) return;
        var rect = sprite.GetRect().Grow(4);
        var transform = GetScreenTransform().AffineInverse() * sprite.GetScreenTransform();
        _corners[0] = transform * rect.Position;
        _corners[1] = transform * new Vector2(rect.End.X, rect.Position.Y);
        _corners[2] = transform * rect.End;
        _corners[3] = transform * new Vector2(rect.Position.X, rect.End.Y);
        var color = ShipRelationPalette.For(observer.ShipRuntime.IsAllyOf(ship.ShipRuntime));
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
