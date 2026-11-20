

using System;

namespace sMPGWM.Scripts.InventorySystem;

public interface IInventoryView
{
    InventorySnapshot InventorySnapshot { get; }
    event Action<InventorySnapshot>? Changed;
}
