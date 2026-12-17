namespace sMPGWM.Scripts.LoadoutSystem;

public sealed record LoadoutEquipmentEntry(string Slot, string ItemId)
{
    public string?[] RuntimeIds { get; init; } = [];
}
