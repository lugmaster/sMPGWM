using sMPGWM.Scripts.GameplayDataSystem;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
namespace sMPGWM.Tests;
internal sealed class ShipItemTestContext : IDisposable
{
    private readonly ShipController _ship;
    public PlayerSession PlayerSession { get; }
    public ItemStore ItemStore => _ship.InventoryController.ItemStore;
    public InventoryController InventoryController => _ship.InventoryController;
    public EquipmentController EquipmentController => _ship.EquipmentController;
    public ShipItemTestContext()
    {
        var store = new ItemStore();
        _ship = ShipFactory.Create(GameplayDefinitions.Current.Ships.GetById("fighter"), "11111111111111111111111111111111", Vector2.Zero, 0, Vector2.Zero, store, false, null);
        PlayerSession = new() { ControllingPeerId = 1 };
        PlayerSession.AssignShip(_ship);
    }
    public TransferResult Transfer(TransferRequest request) => PlayerSession.Transfer(request);
    public bool Provides(string slot, long source, string ability)
    {
        var index = EquipmentController.FindSlot(slot);
        if (index < 0 || source <= 0 || EquipmentController.EquipmentSnapshot.Slots[index] is not { } item || item.Id.Value != (ulong)source) return false;
        foreach (var id in item.ItemDefinition.AbilityIds) if (id == ability) return true;
        return false;
    }
    public void Dispose()
    {
        PlayerSession.Dispose();
        _ship.ReleaseEquipment();
        _ship.ShipRuntime.Dispose();
        _ship.Free();
    }
}
