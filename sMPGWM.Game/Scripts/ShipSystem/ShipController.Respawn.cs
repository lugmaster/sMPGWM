using Godot;

namespace sMPGWM.Scripts.ShipSystem;

public partial class ShipController
{
    internal void ResetForRespawn(Vector2 origin, float rotation)
    {
        ClearInput();
        foreach (var item in EquipmentController.ItemContainer.Entities) item?.WeaponRuntimeState?.ReloadFully(resetCooldown: true);
        foreach (var item in InventoryController.ItemContainer.Entities) item?.WeaponRuntimeState?.ReloadFully(resetCooldown: true);
        ShipRuntime.ResetForRespawn();
        Teleport(origin, rotation, Vector2.Zero);
        ShipPresentation.Snap();
        Show();
    }
}
