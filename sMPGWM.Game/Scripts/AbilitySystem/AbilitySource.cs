using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;

namespace sMPGWM.Scripts.AbilitySystem;

public readonly record struct AbilitySource(AbilitySourceKind Kind, string Key, long Entity)
{
    public static AbilitySource Equipment(string slot, long entity) => new(AbilitySourceKind.Equipment, slot, entity);
    public static AbilitySource Consumable(string definition, long entity) => new(AbilitySourceKind.Consumable, definition, entity);

    public bool IsValid => Kind is AbilitySourceKind.Equipment or AbilitySourceKind.Consumable &&
        Key is { Length: > 0 and <= 64 } && Entity > 0;

    internal long Owner(GameplayCatalogues definitions) => Kind == AbilitySourceKind.Equipment
        ? Entity : -1L - definitions.Items.GetIndexById(Key);

    public bool TryResolve(string abilityId, EquipmentController? equipment, InventoryController? inventory,
        out ItemEntity item, out int index)
    {
        item = null!;
        index = -1;
        if (!IsValid || equipment == null) return false;
        if (Kind == AbilitySourceKind.Equipment)
        {
            var slot = equipment.FindSlot(Key);
            if (slot < 0 || equipment.EquipmentSnapshot.Slots[slot] is not { } module ||
                !module.TryGetAbility(abilityId, out var provider, out index) ||
                provider == null || provider.Id.Value != (ulong)Entity) return false;
            item = provider;
            return true;
        }
        if (inventory == null || !ItemHotbarPolicy.IsEquipped(equipment, Key)) return false;
        var slots = inventory.InventorySnapshot.Slots;
        for (var i = 0; i < slots.Count; i++)
        {
            if (slots[i] is not { } stack || stack.Id.Value != (ulong)Entity || stack.DefinitionId != Key ||
                !ItemHotbarPolicy.IsConsumable(stack.ItemDefinition) || stack.ItemDefinition.Abilities[0].AbilityId != abilityId) continue;
            item = stack;
            index = 0;
            return true;
        }
        return false;
    }
}
