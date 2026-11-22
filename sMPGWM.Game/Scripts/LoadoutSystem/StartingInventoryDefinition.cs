using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.LoadoutSystem;

public sealed record StartingInventoryDefinition : GameplayDefinition
{
    public IReadOnlyList<StartingInventoryEntry> Items { get; }

    internal StartingInventoryDefinition(string id, string name, StartingInventoryEntry[] items) : base(id, name, "", null)
    {
        Items = Array.AsReadOnly((StartingInventoryEntry[])items.Clone());
    }
}
