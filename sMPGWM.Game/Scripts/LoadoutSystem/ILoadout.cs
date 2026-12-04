using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.LoadoutSystem;

public interface ILoadout
{
    long StartingCurrency { get; }
    IReadOnlyList<AbilitySelectionEntry> SelectedAbilities => Array.Empty<AbilitySelectionEntry>();
    void ValidateDefinitions(DefinitionSet<ItemDefinition> items);
    void Equip(ShipController ship, InventoryController inventory);
}
