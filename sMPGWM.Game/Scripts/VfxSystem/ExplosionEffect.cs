using Godot;

namespace sMPGWM.Scripts.VfxSystem;

public partial class ExplosionEffect : Sprite2D
{
    private double _elapsed;
    private ExplosionDefinition _definition = null!;

    public static void Play(Node parent, Vector2 position, ExplosionDefinition? definition)
    {
        if (definition == null || !parent.IsInsideTree()) return;
        var texture = GD.Load<Texture2D>(definition.TexturePath);
        if (texture == null) return;
        var effect = new ExplosionEffect
        {
            _definition = definition, Texture = texture,
            Hframes = definition.Columns, Vframes = definition.Rows,
            Scale = Vector2.One * definition.Scale, ZIndex = 100,
            TextureFilter = TextureFilterEnum.Nearest
        };
        parent.AddChild(effect);
        effect.GlobalPosition = position;
    }

    public override void _Process(double delta)
    {
        _elapsed += delta;
        var frame = _elapsed * _definition.FramesPerSecond;
        if (frame >= _definition.FrameCount) { QueueFree(); return; }
        Frame = (int)frame;
    }
}
