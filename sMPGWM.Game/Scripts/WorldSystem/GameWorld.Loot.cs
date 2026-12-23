using System;
using Godot;
using sMPGWM.Scripts.CollisionSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private WorldLootStore? _loot;
    private LootPresentation? _lootPresentation;
    internal event Action<int, int>? LootCollected;
    internal event Action<Vector2>? AsteroidDroppedLoot;
    public WorldLootStore Loot => _loot ??= new WorldLootStore(ItemStore);
    [Export] public float PickupRadius { get; set; } = 30;

    public bool SpawnResourceLoot(string definitionId, int quantity, Vector2 contact, Vector2 outward)
    {
        if (!AuthoritativeItems || !outward.IsFinite()) return false;
        if (outward.LengthSquared() < 0.001f) outward = Vector2.Right;
        else outward = outward.Normalized();
        return Loot.Spawn(definitionId, quantity, contact + outward * 8, outward * 18);
    }

    public void StepLoot(double seconds, Func<int, bool> ready)
    {
        if (!AuthoritativeItems || _loot == null || _loot.Drops.Count == 0) return;
        _loot.Advance(seconds);
        var radius = PickupRadius;
        var extent = Vector2.One * radius;
        var size = extent * 2;
        foreach (var player in Participants)
        {
            if (!ready(player.ControllingPeerId) || player.ControlledShip is not { } ship || !ship.ShipRuntime.IsAlive) continue;
            var assets = ShipPreparation.Get(ship.Definition.Presentation);
            var transform = ship.GlobalTransform;
            var bounds = transform * assets.ColliderBounds;
            var collected = 0;
            for (var i = _loot.Drops.Count - 1; i >= 0; i--)
            {
                var drop = _loot.Drops[i];
                if (bounds.Intersects(new Rect2(drop.Position - extent, size), true) &&
                    PolygonCollision.OverlapsCircle(assets.Collider, transform, drop.Position, radius) &&
                    _loot.Collect(drop.Id, ship.InventoryController.ItemContainer) > 0)
                    collected++;
            }
            if (collected > 0) LootCollected?.Invoke(player.ControllingPeerId, collected);
        }
    }

    public override void _Process(double delta)
    {
        if (_asteroidReconcileQueued) ReconcileAsteroids();
        ContinueAsteroidPreparation();
        if (_loot == null) return;
        if (_lootPresentation == null)
        {
            _lootPresentation = new LootPresentation { Loot = _loot };
            AddChild(_lootPresentation);
        }
    }

    private void ClearLoot()
    {
        _loot?.Dispose();
        _loot = null;
        _lootPresentation?.QueueFree();
        _lootPresentation = null;
    }
}
