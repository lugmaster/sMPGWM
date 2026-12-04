using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.LoadoutSystem;

public sealed record LoadoutDefinition : GameplayDefinition
{
    public required long StartingCurrency { get; init; }
    public required string StartingInventoryId { get; init; }
    public IReadOnlyList<LoadoutEquipmentEntry> Equipment { get; }
    public IReadOnlyList<string> PrimaryWeapons { get; }
    public IReadOnlyList<string> SecondaryWeapons { get; }
    public IReadOnlyList<string> PrimaryTools { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> SecondaryTools { get; init; } = Array.Empty<string>();
    public IReadOnlyList<AbilitySelectionEntry> SelectedAbilities { get; }

    internal LoadoutDefinition(string id, string name, LoadoutEquipmentEntry[] equipment,
        string[] primary, string[] secondary, AbilitySelectionEntry[] abilities) : base(id, name, "", null)
    {
        Equipment = Array.AsReadOnly((LoadoutEquipmentEntry[])equipment.Clone());
        PrimaryWeapons = Array.AsReadOnly((string[])primary.Clone());
        SecondaryWeapons = Array.AsReadOnly((string[])secondary.Clone());
        SelectedAbilities = Array.AsReadOnly((AbilitySelectionEntry[])abilities.Clone());
    }
}
