using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.LoadoutSystem;

public interface ILoadout
{
    void ValidateDefinitions(DefinitionSet<ItemDefinition> items);
    void Equip(ShipController ship, InventoryController inventory);
}
