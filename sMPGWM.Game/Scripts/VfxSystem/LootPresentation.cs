using Godot;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.VfxSystem;

/// <summary>A reusable canvas batches all orbs without physics objects or per-orb nodes.</summary>
public partial class LootPresentation : Node2D
{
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
        foreach (var drop in Loot.Drops)
        {
            DrawCircle(drop.Position, 8, new Color(1, 1, 1, 0.04f));
            DrawCircle(drop.Position, 6, new Color(1, 1, 1, 0.1f));
            DrawCircle(drop.Position, 4, new Color(1, 1, 1, 0.3f));
            DrawCircle(drop.Position, 2, Colors.White);
        }
    }
}
