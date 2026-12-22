using System;
using Godot;

namespace sMPGWM.Scripts.VfxSystem;

public sealed record WeaponSpriteDefinition(string TexturePath, int Columns, int Rows, int FrameCount,
    double FramesPerSecond, Vector2 Offset, Rect2I? Region = null, TracerGlowStyle GlowStyle = TracerGlowStyle.Energy)
{
    internal void Validate(string field, Vector2I? textureSize = null)
    {
        if (Columns <= 0 || Rows <= 0 || FrameCount <= 0 || FrameCount > (long)Columns * Rows)
            throw new ArgumentException($"{field}.FrameCount must fit the {Columns}×{Rows} grid.");
        if (FramesPerSecond <= 0 || !double.IsFinite(FramesPerSecond) || !double.IsFinite(FrameCount / FramesPerSecond))
            throw new ArgumentException($"{field}.FramesPerSecond must give a finite positive duration.");
        if (!Offset.IsFinite())
            throw new ArgumentException($"{field}.Offset must contain two finite coordinates.");
        if (Region is { } region)
        {
            if (region.Position.X < 0 || region.Position.Y < 0 || region.Size.X <= 0 || region.Size.Y <= 0)
                throw new ArgumentException($"{field}.Region requires a nonnegative origin and positive size.");
            if (textureSize is { } bounds && (region.Position.X > bounds.X - region.Size.X ||
                region.Position.Y > bounds.Y - region.Size.Y))
                throw new ArgumentException($"{field}.Region {region} exceeds the texture size {bounds}.");
        }
        if ((Region?.Size ?? textureSize) is { } size &&
            (size.X < Columns || size.Y < Rows || size.X % Columns != 0 || size.Y % Rows != 0))
            throw new ArgumentException($"{field} cannot divide {size} pixels into a {Columns}×{Rows} grid.");
    }
}
