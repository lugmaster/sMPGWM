using System;
using Godot;

namespace sMPGWM.Scripts.VfxSystem;

public sealed class WeaponPresentationProfile
{
    internal WeaponPresentationDefinition Definition { get; }
    public string Id => Definition.Id;
    public PackedScene Muzzle { get; }
    public PackedScene? Tracer { get; }
    public PackedScene? Projectile { get; }
    public StringName? ProjectileAnimation { get; }
    public PackedScene Impact { get; }
    public StringName MuzzleAnimation { get; }
    public StringName ImpactAnimation { get; }
    public AudioStream Audio { get; }
    internal ShaderMaterial? MuzzleMaterial { get; }
    internal ShaderMaterial? TracerMaterial { get; }
    internal ShaderMaterial? ImpactMaterial { get; }
    internal double[] MuzzleFrameEnds { get; }
    internal double[]? ProjectileFrameEnds { get; }
    internal double[] ImpactFrameEnds { get; }
    public double MuzzleDuration => MuzzleFrameEnds[^1];
    public double TracerDuration => Definition.TracerDurationMs / 1000d;
    public double ImpactDuration => ImpactFrameEnds[^1];

    internal WeaponPresentationProfile(WeaponPresentationDefinition definition, PackedScene muzzle, PackedScene flight,
        PackedScene impact, AudioStream audio, ShaderMaterial? muzzleMaterial, ShaderMaterial? tracerMaterial,
        ShaderMaterial? impactMaterial)
    {
        Definition = definition;
        Muzzle = muzzle;
        Impact = impact;
        Audio = audio;
        MuzzleMaterial = muzzleMaterial;
        TracerMaterial = tracerMaterial;
        ImpactMaterial = impactMaterial;
        MuzzleAnimation = new(definition.MuzzleAnimation);
        ImpactAnimation = new(definition.ImpactAnimation);
        MuzzleFrameEnds = ReadFrameEnds(Muzzle, MuzzleAnimation);
        ImpactFrameEnds = ReadFrameEnds(Impact, ImpactAnimation);
        if (definition.ProjectileAnimation != null)
        {
            Projectile = flight;
            ProjectileAnimation = new(definition.ProjectileAnimation);
            ProjectileFrameEnds = ReadFrameEnds(Projectile, ProjectileAnimation);
            return;
        }
        Tracer = flight;
        var node = Tracer.Instantiate() ?? throw new InvalidOperationException("Invalid tracer scene: " + Tracer.ResourcePath);
        try
        {
            if (node is not Node2D || node.GetNodeOrNull<Sprite2D>("Visual")?.Texture == null)
                throw new InvalidOperationException("Expected a Node2D with a textured Sprite2D named Visual: " + Tracer.ResourcePath);
        }
        finally { node.Free(); }
    }

    private static double[] ReadFrameEnds(PackedScene scene, StringName animation)
    {
        var node = scene.Instantiate() ?? throw new InvalidOperationException("Invalid weapon scene: " + scene.ResourcePath);
        try
        {
            var sprite = node.GetNodeOrNull<AnimatedSprite2D>("Visual");
            if (node is not Node2D || sprite?.SpriteFrames is not { } frames)
                throw new InvalidOperationException("Expected a Node2D with an AnimatedSprite2D named Visual: " + scene.ResourcePath);
            if (!frames.HasAnimation(animation))
                throw new InvalidOperationException($"Missing animation '{animation}' in {scene.ResourcePath}.");
            var count = frames.GetFrameCount(animation);
            var speed = frames.GetAnimationSpeed(animation);
            if (count == 0 || !double.IsFinite(speed) || speed <= 0)
                throw new InvalidOperationException("Invalid weapon animation: " + scene.ResourcePath);
            var ends = new double[count];
            var duration = 0d;
            for (var i = 0; i < count; i++)
            {
                var frame = frames.GetFrameDuration(animation, i) / speed;
                if (!double.IsFinite(frame) || frame <= 0 || frames.GetFrameTexture(animation, i) == null)
                    throw new InvalidOperationException($"Invalid weapon animation frame {i}: {scene.ResourcePath}");
                ends[i] = duration += frame;
            }
            return ends;
        }
        finally { node.Free(); }
    }

}
