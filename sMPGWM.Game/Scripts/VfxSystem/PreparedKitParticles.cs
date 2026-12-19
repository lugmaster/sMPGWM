using System;
using Godot;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed class PreparedKitParticles
{
    private const float Lifetime = .8f, Explosiveness = .25f;
    internal const int DurationTicks = (int)(Lifetime * (2 - Explosiveness) * SimulationTiming.StepsPerSecond);
    private readonly ShaderMaterial _motion;
    private readonly ShaderMaterial _spark;
    private readonly ImageTexture _texture;

    internal PreparedKitParticles(Shader motion, Shader spark)
    {
        if (motion.GetMode() != Shader.Mode.Particles)
            throw new InvalidOperationException("Expected a particles shader: " + motion.ResourcePath);
        _motion = new() { Shader = motion };
        _spark = new() { Shader = spark };
        _texture = BakeSpark();
    }

    internal GpuParticles2D CreateEmitter() => new()
    {
        Emitting = false, OneShot = true, LocalCoords = true, FixedFps = SimulationTiming.StepsPerSecond,
        Amount = 72, Lifetime = Lifetime, Explosiveness = Explosiveness, Randomness = .6f,
        Texture = _texture, TextureFilter = CanvasItem.TextureFilterEnum.Linear,
        ProcessMaterial = _motion, Material = _spark, ZIndex = 10,
        VisibilityRect = new(-72, -176, 144, 256)
    };

    private static ImageTexture BakeSpark()
    {
        // Bake the diamond, halo and trailing streak into one shared intensity mask.
        const int width = 24, height = 40;
        var pixels = new byte[width * height];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var dx = MathF.Abs(x + .5f - width / 2);
            var dy = y + .5f - 12;
            var diamond = 1 - Mathf.SmoothStep(1.1f, 3.2f, dx + MathF.Abs(dy) * .63f);
            var halo = .4f * MathF.Exp(-.034f * (dx * dx + dy * dy));
            var tail = dy > 0 ? .8f * MathF.Exp(-.55f * dx * dx) * (1 - Mathf.SmoothStep(0, 27, dy)) : 0;
            pixels[y * width + x] = (byte)(255 * MathF.Min(1, halo + MathF.Max(diamond, tail)));
        }
        using var mask = Image.CreateFromData(width, height, false, Image.Format.R8, pixels);
        return ImageTexture.CreateFromImage(mask);
    }
}
