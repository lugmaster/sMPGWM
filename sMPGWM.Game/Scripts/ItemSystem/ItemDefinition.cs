using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.ItemSystem;

public abstract record ItemDefinition(string id, string displayName, string categoryName, string description,
    bool canStack, int stackLimit, IconDefinition icon)
    : GameplayDefinition(id, displayName, description, icon)
{
    public int? Tier { get; init; }
    public required double Mass { get; init; }
    public AbilitySystem.AbilitySourceEntry[] Abilities { get; init; } = [];
    public RuntimeSlotDefinition? RuntimeSlots { get; init; }
    public System.Collections.Generic.IReadOnlyList<ItemBehaviourGrant> BehaviourGrants { get; init; } = System.Array.Empty<ItemBehaviourGrant>();
    public string CategoryName { get; } = categoryName;
    public string CategoryId { get; init; } = "";
    public string ItemKind { get; init; } = "";
    public bool CanStack { get; } = canStack;
    public int StackLimit { get; } = stackLimit;
}
