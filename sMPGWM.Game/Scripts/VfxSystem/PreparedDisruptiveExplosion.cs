using System;
using Godot;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed class PreparedDisruptiveExplosion
{
    internal const int BurstFrames = 32, PulseFrames = 11, OrbFrames = 48;
    internal const float ParticleRadius = 200;
    internal Texture2D Burst { get; }
    internal Texture2D Pulse { get; }
    internal Texture2D Orb { get; }
    private readonly QuadMesh _quad = new() { Size = Vector2.One };
    private readonly ShaderMaterial _cloud;
    private readonly CanvasItemMaterial _flash = new()
    {
        BlendMode = CanvasItemMaterial.BlendModeEnum.Add,
        LightMode = CanvasItemMaterial.LightModeEnum.Unshaded,
        ParticlesAnimation = true, ParticlesAnimHFrames = PulseFrames, ParticlesAnimVFrames = 1, ParticlesAnimLoop = true
    };
    private readonly ParticleProcessMaterial _motion = new()
    {
        ParticleFlagDisableZ = true, Direction = Vector3.Right, Spread = 180, Gravity = Vector3.Zero,
        InitialVelocityMin = 340, InitialVelocityMax = 510, DampingMin = 420, DampingMax = 540,
        LifetimeRandomness = .38f, AngleMin = -180, AngleMax = 180,
        AngularVelocityMin = -230, AngularVelocityMax = 230, ScaleMin = .52f, ScaleMax = 1.24f,
        AnimOffsetMax = 1, AnimSpeedMin = 1.2f, AnimSpeedMax = 2.7f,
        ColorRamp = new GradientTexture1D
        {
            Gradient = new Gradient
            {
                Offsets = [0, .45f, 1],
                Colors = [Colors.White, new(.64f, .94f, 1f), new(.15f, .64f, 1f, 0)]
            }
        }
    };

    internal PreparedDisruptiveExplosion(Texture2D burst, Texture2D pulse, Texture2D orb, Shader storm)
    {
        Burst = Strip(burst, BurstFrames);
        Pulse = Strip(pulse, PulseFrames);
        Orb = Strip(orb, OrbFrames);
        _cloud = new() { Shader = storm };
        using var noise = new FastNoiseLite { Frequency = .055f, FractalOctaves = 4 };
        using var vapor = noise.GetSeamlessImage(256, 256);
        _cloud.SetShaderParameter("vapor", ImageTexture.CreateFromImage(vapor));
    }

    private static Texture2D Strip(Texture2D sheet, int frames)
    {
        if (sheet.GetWidth() != sheet.GetHeight() * frames)
            throw new InvalidOperationException($"Expected {frames} square frames in {sheet.ResourcePath}.");
        return sheet;
    }

    internal MeshInstance2D CreateCloud() => new() { Mesh = _quad, Material = _cloud, ZIndex = -1 };

    internal GpuParticles2D CreateLightning() => new()
    {
        Emitting = false, OneShot = true, LocalCoords = true, FixedFps = SimulationTiming.StepsPerSecond,
        Amount = 68, Lifetime = .54, Explosiveness = .91f, Texture = Pulse,
        Material = _flash, ProcessMaterial = _motion, TextureFilter = CanvasItem.TextureFilterEnum.Linear,
        VisibilityRect = new(-256, -256, 512, 512)
    };
}
