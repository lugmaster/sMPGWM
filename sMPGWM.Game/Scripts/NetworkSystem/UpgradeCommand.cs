using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.NetworkSystem;

internal sealed record UpgradeCommand(long Request, int Ship, long Generation, long Station, long DockingRevision,
    long InventoryRevision, ItemEntityId Equipment, ItemEntityId[] Ingredients, int[] ModifierIndices);
