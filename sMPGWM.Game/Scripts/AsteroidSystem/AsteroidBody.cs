using Godot;

namespace sMPGWM.Scripts.AsteroidSystem;

public partial class AsteroidBody : StaticBody2D
{
    public long AsteroidInstanceId { get; internal set; }
    public int FieldId { get; internal set; }
    public long Generation { get; internal set; }
    public int Slot { get; internal set; } = -1;
    internal Rid FieldCanvas;

    public override void _Notification(int what)
    {
        if (what == NotificationEnterCanvas && FieldCanvas.IsValid)
            RenderingServer.CanvasItemSetParent(GetCanvasItem(), FieldCanvas);
    }
}
