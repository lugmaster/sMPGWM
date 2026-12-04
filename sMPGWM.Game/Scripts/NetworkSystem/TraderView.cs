using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;

namespace sMPGWM.Scripts.NetworkSystem;

public sealed class TraderView
{
    public long Station { get; }
    public long Token { get; }
    public long Revision => InventorySnapshot.Revision;
    public long Balance { get; }
    public long RestockTarget { get; }
    public IReadOnlyList<int> Definitions { get; }
    public IReadOnlyList<long> Stock { get; }
    public InventorySnapshot InventorySnapshot { get; }

    internal TraderView(long station, long token, long balance, long restockTarget,
        int[] definitions, InventorySnapshot inventory)
    {
        Station = station; Token = token; Balance = balance; RestockTarget = restockTarget;
        Definitions = Array.AsReadOnly(definitions);
        InventorySnapshot = inventory;
        var stock = new long[definitions.Length];
        var catalogue = GameplayDefinitions.Current.Items.All;
        foreach (var item in inventory.Slots)
        {
            if (item == null) continue;
            for (var index = 0; index < definitions.Length; index++)
                if (catalogue[definitions[index]].Id == item.DefinitionId)
                { stock[index] += item.Count; break; }
        }
        Stock = Array.AsReadOnly(stock);
    }
}
