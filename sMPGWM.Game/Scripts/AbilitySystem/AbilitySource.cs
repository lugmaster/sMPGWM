using System;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;

namespace sMPGWM.Scripts.AbilitySystem;

public readonly record struct AbilitySource(AbilitySourceKind Kind, string Key, long Entity)
{
    public static AbilitySource Equipment(string slot, long entity) => new(AbilitySourceKind.Equipment, slot, entity);
    public static AbilitySource Grant(string source) => new(AbilitySourceKind.Grant, source, 0);
    public static AbilitySource AllShips => new(AbilitySourceKind.AllShips, "", 0);
    public static AbilitySource Consumable(string definition, long entity) => new(AbilitySourceKind.Consumable, definition, entity);

    public bool IsValid => Kind switch
    {
        AbilitySourceKind.Equipment => Key is { Length: > 0 and <= 64 } && Entity > 0,
        AbilitySourceKind.Consumable => Key is { Length: > 0 and <= 64 } && Entity > 0,
        AbilitySourceKind.Grant => Key is { Length: > 0 and <= 64 } && Entity == 0 &&
            !Key.StartsWith("item:", StringComparison.Ordinal),
        AbilitySourceKind.AllShips => Key == "" && Entity == 0,
        _ => false
    };

    public bool IsAvailable(AbilityDefinition ability, ShipRuntime caster, EquipmentController? equipment, InventoryController? inventory = null) =>
        IsValid && caster.AbilityAdmissionAvailable && (Kind switch
        {
            AbilitySourceKind.Equipment => Provides(equipment, ability.Id),
            AbilitySourceKind.Consumable => equipment != null && ItemHotbarPolicy.IsEquipped(equipment, Key) &&
                ProvidesConsumable(inventory, ability.Id),
            AbilitySourceKind.Grant => caster.AbilityGrants.ContainsSource(Key, ability.Id),
            AbilitySourceKind.AllShips => ability.Availability == AbilityAvailability.AllShips,
            _ => false
        });
    private bool ProvidesConsumable(InventoryController? inventory, string ability)
    {
        if (inventory == null) return false;
        var slots = inventory.InventorySnapshot.Slots;
        for (var slot = 0; slot < slots.Count; slot++)
        {
            var item = slots[slot];
            if (item == null || item.Id.Value != (ulong)Entity || item.DefinitionId != Key ||
                !ItemHotbarPolicy.IsConsumable(item.ItemDefinition.CategoryName)) continue;
            var ids = item.ItemDefinition.AbilityIds;
            for (var index = 0; index < ids.Count; index++)
                if (ids[index] == ability) return true;
        }
        return false;
    }
    private bool Provides(EquipmentController? equipment, string ability)
    {
        if (equipment == null) return false;
        var index = equipment.FindSlot(Key);
        if (index < 0 || equipment.EquipmentSnapshot.Slots[index] is not { } item || item.Id.Value != (ulong)Entity) return false;
        var ids = item.ItemDefinition.AbilityIds;
        for (var i = 0; i < ids.Count; i++)
            if (ids[i] == ability) return true;
        return false;
    }
}
