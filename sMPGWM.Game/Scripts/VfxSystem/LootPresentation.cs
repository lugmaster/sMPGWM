using Godot;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.VfxSystem;

/// <summary>A reusable canvas batches all orbs without physics objects or per-orb nodes.</summary>
public partial class LootPresentation : Node2D
{
    private const float OrbScale = 1.2f;

    public WorldLootStore Loot { get; set; } = null!;
    private long _revision = -1;
    public override void _Process(double delta)
    {
        if (_revision == Loot.Revision) return;
        _revision = Loot.Revision;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var drops = Loot.Drops;
        for (var i = 0; i < drops.Count; i++)
        {
            var drop = drops[i];
            var color = drop.IsResource ? Colors.Orange : Colors.Red;
            DrawCircle(drop.Position, 8 * OrbScale, new Color(color, 0.04f));
            DrawCircle(drop.Position, 6 * OrbScale, new Color(color, 0.1f));
            DrawCircle(drop.Position, 4 * OrbScale, new Color(color, 0.3f));
            DrawCircle(drop.Position, 2 * OrbScale, color);
        }
    }
}
