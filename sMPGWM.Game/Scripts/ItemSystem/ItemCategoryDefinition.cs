using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.ItemSystem;

public sealed record ItemCategoryDefinition(string id, string displayName, IconDefinition icon)
    : GameplayDefinition(id, displayName, "", icon)
{
    public required string ItemKind { get; init; }
    public string? DropTexturePath { get; init; }
    public IReadOnlyList<ItemDropGroup> DropGroups { get; init; } = [];
    public string? EquipmentCategoryId { get; init; }
    public string? TabCategoryId { get; init; } = id;
    public bool CanStack { get; init; }
    public int StackLimit { get; init; } = 1;
}
