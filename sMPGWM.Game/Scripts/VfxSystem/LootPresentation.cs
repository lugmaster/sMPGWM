using Godot;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.VfxSystem;

/// <summary>One canvas draws all pickups, with the glows behind overlapping sprites.</summary>
public partial class LootPresentation : Node2D
{
    private static readonly Vector2 SpriteSize = new(22, 22);
    private static readonly Vector2 GlowSize = new(36, 36);
    private readonly GradientTexture2D _glow = new()
    {
        Width = 36, Height = 36,
        Fill = GradientTexture2D.FillEnum.Radial,
        FillFrom = new(.5f, .5f), FillTo = new(1, .5f),
        Gradient = new Gradient
        {
            Offsets = [0, .45f, 1],
            Colors = [new(1, 1, 1, .35f), new(1, 1, 1, .18f), new(1, 1, 1, 0)]
        }
    };

    public WorldLootStore Loot { get; set; } = null!;
    private long _revision = -1;

    public override void _Ready() => TextureFilter = TextureFilterEnum.Nearest;

    public override void _Process(double delta)
    {
        if (_revision == Loot.Revision) return;
        _revision = Loot.Revision;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var drops = Loot.Drops;
        var assets = VfxAssetProvider.Current;
        for (var i = 0; i < drops.Count; i++)
        {
            var drop = drops[i];
            var glow = drop.ItemDefinition is ResourceItemDefinition ? Colors.Orange : Colors.Red;
            DrawTextureRect(_glow, new Rect2(drop.Position - GlowSize * .5f, GlowSize), false, glow);
        }
        for (var i = 0; i < drops.Count; i++)
        {
            var drop = drops[i];
            var (texture, tint) = assets.GetLootSprite(drop.ItemDefinition.DropPresentation);
            DrawTextureRect(texture, new Rect2(drop.Position - SpriteSize * .5f, SpriteSize), false, tint);
        }
    }
}
