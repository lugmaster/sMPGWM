namespace sMPGWM.Scripts.NetworkSystem;

internal sealed class StationServiceSession(int entity, long generation, long station, long token,
    long dockingRevision, long openGeneration, long deadline = long.MaxValue)
{
    internal readonly int Entity = entity;
    internal readonly long Generation = generation, Station = station, Token = token;
    internal readonly long DockingRevision = dockingRevision, OpenGeneration = openGeneration;
    internal long Deadline = deadline;
    internal long PublishedRevision = -1, PublishedWalletRevision = -1;
    internal long PublishedInventoryRevision = -1, PublishedEquipmentRevision = -1;
    internal CraftingView? PublishedCraftingView;
}
