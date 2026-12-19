using sMPGWM.Scripts.EquipmentSystem;

namespace sMPGWM.Scripts.ItemSystem.Hotbar;

public readonly record struct HotbarAssignmentRequest(ulong Session, long HotbarRevision, int Position,
    ItemCellAddress Source, ItemEntityId Entity, long InventoryRevision, long EquipmentRevision)
{
    public string? AbilityId { get; init; }
    public bool ToolAction { get; init; }
}
