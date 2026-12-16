using System;
using Godot;

namespace sMPGWM.Scripts.VfxSystem;

public sealed class PreparedWeaponSprite
{
    private readonly ShaderMaterial? _material;
    private readonly Rect2I _sheet;
    public WeaponSpriteDefinition Definition { get; }
    public Texture2D Texture { get; }
    public double Duration => Definition.FrameCount / Definition.FramesPerSecond;

    internal PreparedWeaponSprite(string field, WeaponSpriteDefinition definition, Texture2D texture, ShaderMaterial? material)
    {
        var size = new Vector2I(texture.GetWidth(), texture.GetHeight());
        definition.Validate($"{field} ({definition.TexturePath})", size);
        _sheet = definition.Region ?? new Rect2I(Vector2I.Zero, size);
        Definition = definition;
        Texture = texture;
        _material = material;
    }

    internal Sprite2D CreateSprite() => new()
    {
        Texture = Texture,
        TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
        Material = _material,
        RegionEnabled = Definition.Region.HasValue,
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
