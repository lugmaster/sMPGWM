using System;
using Godot;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private WorldLootStore? _loot;
    private LootPresentation? _lootPresentation;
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
        if (!AuthoritativeItems || _loot == null) return;
        _loot.Advance(seconds);
        var radiusSquared = PickupRadius * PickupRadius;
        foreach (var player in Participants)
        {
            if (!ready(player.ControllingPeerId) || player.ControlledShip is not { } ship || !ship.ShipRuntime.IsAlive) continue;
            for (var i = _loot.Drops.Count - 1; i >= 0; i--)
            {
                var drop = _loot.Drops[i];
                if (ship.GlobalPosition.DistanceSquaredTo(drop.Position) <= radiusSquared)
                    _loot.Collect(drop.Id, ship.InventoryController.ItemContainer);
            }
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
