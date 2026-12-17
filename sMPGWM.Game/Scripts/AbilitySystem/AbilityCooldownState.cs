namespace sMPGWM.Scripts.AbilitySystem;

public readonly record struct AbilityCooldownState(string AbilityId, long Deadline, long Owner)
{
    internal bool ValidFor(GameplayDataSystem.GameplayCatalogues data, long tick)
    {
        if (Owner == long.MaxValue || Deadline <= tick || Deadline - tick > 216000 ||
            !data.AbilityDefinitions.TryGetById(AbilityId, out _)) return false;
        if (Owner >= 0) return true;
        if (Owner < -data.Items.All.Count || data.Items.All[(int)(-Owner - 1)] is not ItemSystem.ConsumableItemDefinition item) return false;
        return item.Abilities.Length == 1 && item.Abilities[0].AbilityId == AbilityId && Deadline - tick <= item.Abilities[0].CooldownTicks;
    }
}
