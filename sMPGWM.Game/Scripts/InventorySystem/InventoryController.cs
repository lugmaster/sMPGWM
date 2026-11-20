using System;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.InventorySystem;
public sealed class InventoryController : IDisposable, IInventoryView
{
    // TODO move capacity and growth decisions to the container. 
    public const int InitialCapacity = 192;
    public const int GrowthChunk = 64;

    private bool _disposed;

    public ItemStore ItemStore { get; }
    public ItemContainer ItemContainer { get; }
    private InventorySnapshot? _snapshot;
    private ItemEntity?[]? _snapshotEntities;
    public InventorySnapshot InventorySnapshot => _snapshot is { } snapshot && snapshot.Revision == ItemContainer.Revision &&
        (_disposed || ReferenceEquals(_snapshotEntities, ItemContainer.Entities))
        ? snapshot : _snapshot = new InventorySnapshot(ItemContainer.Revision, _snapshotEntities = ItemContainer.Entities);
    public int Capacity => _disposed ? InventorySnapshot.Capacity : ItemContainer.Capacity;
    public long Revision => _disposed ? InventorySnapshot.Revision : ItemContainer.Revision;
    public event Action<InventorySnapshot>? Changed;
    internal InventoryResult Availability => _disposed ? InventoryResult.Disposed :
        ItemStore.Publishing ? InventoryResult.PublicationInProgress : InventoryResult.Success;

    public InventoryController()
        : this(new ItemStore()) { }

    public InventoryController(ItemStore itemStore)
    {
        ItemStore = itemStore;
        ItemContainer = itemStore.CreateContainer(InitialCapacity, GrowthChunk);
        ItemContainer.Subscribe(NotifyObservers);
    }

    // Subscriber failures are programming errors: propagate them immediately.
    internal void NotifyObservers() => Changed?.Invoke(InventorySnapshot);

    public void Dispose()
    {
        if (_disposed) return;
        _ = InventorySnapshot;
        ItemStore.DestroyContainer(ItemContainer);
        ItemContainer.Unsubscribe(NotifyObservers);
        _disposed = true;
        Changed = null;
    }
}
