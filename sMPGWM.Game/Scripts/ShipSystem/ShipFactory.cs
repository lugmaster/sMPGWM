using System;
using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.ShipSystem;
public static class ShipFactory
{
    public static ShipController Create(ShipDefinition data, string entityId, Vector2 position, float rotation, Vector2 velocity)
        => Create(data, entityId, position, rotation, velocity, new ItemStore(), false);

    public static ShipController Create(ShipDefinition data, string entityId, Vector2 position, float rotation, Vector2 velocity,
        ItemStore store, bool authoritative, Action<ShipController>? initialize = null, bool initializeResources = true)
    {
        ShipController? ship = null;
        try
        {
            ship = GamePlayProvider.CreateShip();
            ship.EntityId = entityId;
            ship.Definition = data;
            ship.ConfigureEquipment(store, authoritative);
            ship.CreateInventory();
            ship.Position = position;
            ship.Rotation = rotation;
            ship.Velocity = velocity;
            var collider = new Vector2[data.ColliderPoints.Count];
            for (var i = 0; i < collider.Length; i++) collider[i] = data.ColliderPoints[i];
            ship.GetNode<CollisionPolygon2D>("CollisionPolygon2D").Polygon = collider;
            ship.GetNode<Sprite2D>("ShipVisuals/Sprite2D").Texture = ResourceLoader.Load<Texture2D>(data.TexturePath)
                ?? throw new InvalidOperationException("Texture unavailable: " + data.TexturePath);
            ship.SetLocalControl(false);
            initialize?.Invoke(ship);
            if (authoritative && initializeResources) ship.ShipRuntime.InitializeResources();
            ship.ShipWeaponController.Refresh();
            ship.RefreshMovementConfiguration();
            return ship;
        }
        catch (Exception e)
        {
            var failure = e;
            try
            {
                if (ship != null)
                {
                    try { ship.ReleaseResources(); }
                    finally { ship.Free(); }
                }
            }
            catch (Exception cleanupError)
            {
                failure = new AggregateException("Ship construction and cleanup failed.", e, cleanupError);
            }
            throw new InvalidOperationException($"Constructing ship '{data.Name}' entity '{entityId}' failed: {e.Message}", failure);
        }
    }
}
