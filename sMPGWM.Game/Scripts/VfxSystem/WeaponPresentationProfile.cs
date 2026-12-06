using System;
using Godot;

namespace sMPGWM.Scripts.VfxSystem;

public sealed class WeaponPresentationProfile
{
    public string Id { get; }
    public PackedScene Muzzle { get; }
    public PackedScene Tracer { get; }
    public PackedScene Impact { get; }
    public AudioStream Audio { get; }
    internal double[] MuzzleFrameEnds { get; }
    internal double[] ImpactFrameEnds { get; }
    public double MuzzleDuration => MuzzleFrameEnds[^1];
    public double ImpactDuration => ImpactFrameEnds[^1];

    internal WeaponPresentationProfile(string id, PackedScene muzzle, PackedScene tracer, PackedScene impact, AudioStream audio)
    {
        if (WeaponPresentationProfiles.IndexOf(id) < 0) throw new ArgumentException("Unknown weapon presentation profile: " + id);
        Id = id;
        Muzzle = muzzle;
        Tracer = tracer;
        Impact = impact;
        Audio = audio;
        MuzzleFrameEnds = ReadFrameEnds(Muzzle);
        ImpactFrameEnds = ReadFrameEnds(Impact);
    }

    private static double[] ReadFrameEnds(PackedScene scene)
    {
        var node = scene.Instantiate<Node2D>();
        try
        {
            var sprite = node.GetNode<AnimatedSprite2D>("Visual");
            var frames = sprite.SpriteFrames;
            var animation = sprite.Animation;
            var count = frames.GetFrameCount(animation);
            var speed = frames.GetAnimationSpeed(animation);
            if (count == 0 || !double.IsFinite(speed) || speed <= 0) throw new InvalidOperationException("Invalid weapon animation.");
            var ends = new double[count];
            var duration = 0d;
            for (var i = 0; i < count; i++)
            {
                var frame = frames.GetFrameDuration(animation, i) / speed;
                if (!double.IsFinite(frame) || frame <= 0) throw new InvalidOperationException("Invalid weapon animation frame.");
                ends[i] = duration += frame;
            }
            return ends;
        }
        finally { node.Free(); }
    }

}
