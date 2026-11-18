using Godot;

namespace sMPGWM.Scripts.ShipSystem;

public partial class ShipController
{
    internal void ResetForRespawn(Vector2 origin, float rotation)
    {
        ClearInput();
        foreach (var item in Equipment.Container.Entities) item?.WeaponState?.ResetForRespawn();
        foreach (var item in Inventory.Container.Entities) item?.WeaponState?.ResetForRespawn();
        Runtime.ResetForRespawn();
        Teleport(origin, rotation, Vector2.Zero);
        AppliedMovementFlags = 0;
        PresentedMovementFlags = 0;
        Presentation.Snap();
        Show();
    }
}
