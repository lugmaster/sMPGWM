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
        _ship.ShipRuntime.AbilityAdmissionAvailable && source.TryResolve(definition.Id, _ship.EquipmentController, _ship.InventoryController, out _, out _);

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
            if (!item.TryGetAbility(definition.Id, out var provider, out _)) continue;
            source = AbilitySource.Equipment(equipment.Definitions[slot].Key, checked((long)provider!.Id.Value));
            return true;
        }
        var inventory = _ship.InventoryController.InventorySnapshot.Slots;
        for (var slot = 0; slot < inventory.Count; slot++)
        {
            if (inventory[slot] is not { } item || !ItemSystem.Hotbar.ItemHotbarPolicy.IsConsumable(item.ItemDefinition) ||
                item.ItemDefinition.Abilities[0].AbilityId != definition.Id ||
                !ItemSystem.Hotbar.ItemHotbarPolicy.IsEquipped(equipment, item.DefinitionId)) continue;
            source = AbilitySource.Consumable(item.DefinitionId, checked((long)item.Id.Value));
            return true;
        }
        return false;
    }
}
