using System;
using Godot;

namespace sMPGWM.Scripts.VfxSystem;

public sealed class PreparedWeaponSprite
{
    private readonly ShaderMaterial? _material;
    private readonly ImageTexture? _baked;
    private readonly Rect2I _sheet;
    public WeaponSpriteDefinition Definition { get; }
    public Texture2D Texture { get; }
    public double Duration => Definition.FrameCount / Definition.FramesPerSecond;

    internal PreparedWeaponSprite(WeaponSpriteDefinition definition, Texture2D texture, Rect2I sheet,
        ShaderMaterial? material, ImageTexture? baked = null)
    {
        _sheet = sheet;
        Definition = definition;
        Texture = texture;
        _material = material;
        _baked = baked;
    }

    internal Sprite2D CreateSprite() => new()
    {
        Texture = _baked ?? Texture,
        TextureFilter = _baked == null ? CanvasItem.TextureFilterEnum.Nearest : CanvasItem.TextureFilterEnum.Linear,
        Material = _material,
        RegionEnabled = _baked == null && Definition.Region.HasValue,
        RegionRect = _sheet,
        Hframes = Definition.Columns,
        Vframes = Definition.Rows,
        Offset = Definition.Offset
    };

    public Rect2I GetFrameRegion(int frame)
    {
        if ((uint)frame >= Definition.FrameCount) throw new ArgumentOutOfRangeException(nameof(frame));
        var size = new Vector2I(_sheet.Size.X / Definition.Columns, _sheet.Size.Y / Definition.Rows);
        var cell = new Vector2I(frame % Definition.Columns, frame / Definition.Columns);
        return new(_sheet.Position + cell * size, size);
    }
}
