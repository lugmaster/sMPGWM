using Godot;

namespace sMPGWM.Scripts.VfxSystem;

public sealed class VfxEffectInstance
{
    public Node2D Node { get; }
    public Node2D? Owner { get; set; }
    public Vector2 Offset { get; set; }
    public Vector2 Origin { get; set; }
    public Vector2 Endpoint { get; set; }
    internal readonly AnimatedSprite2D? Animation;
    internal readonly Sprite2D? Sprite;
    internal readonly ToolBeamEffect? Beam;
    internal readonly Transform2D InitialTransform;
    internal double StartSeconds;
    internal double Duration;
    internal bool Local;
    internal bool Presented;
    internal ulong ProjectileItem;
    internal long ProjectileSequence;
    internal int Frame = -1;

    internal VfxEffectInstance(Node2D node, AnimatedSprite2D? animation)
    {
        Node = node;
        Animation = animation;
        Sprite = node as Sprite2D;
        Beam = node as ToolBeamEffect;
        InitialTransform = node.Transform;
    }
}
