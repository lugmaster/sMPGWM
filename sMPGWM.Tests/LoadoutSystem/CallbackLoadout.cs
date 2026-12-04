using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests.LoadoutSystem;

internal sealed class CallbackLoadout(Action<ShipController, InventoryController> equip) : ILoadout
{
    public long StartingCurrency => 0;
    public void ValidateDefinitions(DefinitionSet<ItemDefinition> items) { }

    public void Equip(ShipController ship, InventoryController inventory) => equip(ship, inventory);
}
