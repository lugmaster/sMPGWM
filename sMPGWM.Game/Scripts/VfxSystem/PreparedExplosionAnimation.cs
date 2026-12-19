using System;
using Godot;

namespace sMPGWM.Scripts.VfxSystem;

public sealed class PreparedExplosionAnimation
{
    public ExplosionDefinition Definition { get; }
    public Texture2D Texture { get; }
    public PreparedSoundEffect? Audio { get; }

    internal PreparedExplosionAnimation(ExplosionDefinition definition, Texture2D texture, PreparedSoundEffect? audio)
    {
        if (definition.Columns <= 0 || definition.Rows <= 0 || definition.FrameCount <= 0 ||
            definition.FrameCount > (long)definition.Columns * definition.Rows ||
            !double.IsFinite(definition.FramesPerSecond) || definition.FramesPerSecond <= 0 ||
            !float.IsFinite(definition.Scale) || definition.Scale <= 0 ||
            texture.GetWidth() < definition.Columns || texture.GetHeight() < definition.Rows ||
            texture.GetWidth() % definition.Columns != 0 || texture.GetHeight() % definition.Rows != 0)
            throw new ArgumentException("Invalid explosion animation or sprite-sheet grid: " + definition.TexturePath);
        Definition = definition;
        Texture = texture;
        Audio = audio;
    }
}
