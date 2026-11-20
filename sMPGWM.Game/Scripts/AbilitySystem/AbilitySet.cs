using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.AbilitySystem;

/// <summary>A live, ship-owned view of ability sources, independent of its controller.</summary>
public sealed class AbilitySet
{
    private readonly ShipController _ship;

    internal AbilitySet(ShipController ship) => _ship = ship;

    public bool Contains(string abilityId) => TryGetSource(abilityId, out _);

    public bool IsAvailable(AbilityDefinition definition, AbilitySource source) =>
        source.IsAvailable(definition, _ship.ShipRuntime, _ship.EquipmentController, _ship.InventoryController);

    public bool TryGetSource(string abilityId, out AbilitySource source)
    {
        source = default;
        return GameplayDefinitions.Current.AbilityDefinitions.TryGetById(abilityId, out var definition) &&
               TryGetSource(definition, out source);
    }

    public bool TryGetSource(AbilityDefinition definition, out AbilitySource source)
    {
        source = default;
        var equipment = _ship.EquipmentController;
        var slots = equipment.EquipmentSnapshot.Slots;
        for (var slot = 0; slot < slots.Count; slot++)
        {
            if (slots[slot] is not { } item) continue;
            var ids = item.ItemDefinition.AbilityIds;
            for (var index = 0; index < ids.Count; index++)
            {
                if (ids[index] != definition.Id) continue;
                source = AbilitySource.Equipment(equipment.Definitions[slot].Key, checked((long)item.Id.Value));
                return true;
            }
        }
        var inventory = _ship.InventoryController.InventorySnapshot.Slots;
        for (var slot = 0; slot < inventory.Count; slot++)
        {
            var item = inventory[slot];
            if (item == null || !ItemSystem.Hotbar.ItemHotbarPolicy.IsConsumable(item.ItemDefinition.CategoryName)) continue;
            var ids = item.ItemDefinition.AbilityIds;
            for (var index = 0; index < ids.Count; index++)
            {
                if (ids[index] != definition.Id) continue;
                source = AbilitySource.Consumable(item.DefinitionId, checked((long)item.Id.Value));
                return true;
            }
        }
        if (_ship.ShipRuntime.AbilityGrants.TryGetNamedSource(definition.Id, out var name))
        {
            source = AbilitySource.Grant(name);
            return true;
        }
        if (definition.Availability != AbilityAvailability.AllShips) return false;
        source = AbilitySource.AllShips;
        return true;
    }
}
