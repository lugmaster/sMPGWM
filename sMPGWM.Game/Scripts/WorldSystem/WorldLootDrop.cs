using Godot;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.WorldSystem;

public sealed class WorldLootDrop(long id, ItemContainer container, Vector2 position, Vector2 drift, long revision = 1)
{
    private ItemContainerState? _items;
    public WorldLootSnapshot Capture(ItemStore store)
    {
        if (_items == null || _items.Revision != Container.Revision)
        {
            var state = store.Capture(Container);
            _items = StorageIdentity == Container.Id ? state : new ItemContainerState(StorageIdentity, state.Revision, 0, state.Slots);
        }
        return new(Id, _items, Position, Drift, Revision);
    }
    public ItemContainerId StorageIdentity { get; internal set; } = container.Id;
    public long Id { get; } = id;
    public ItemContainer Container { get; } = container;
    public ItemEntityId ItemId => Container.Slots[0]!.Value;
    internal bool IsResource => Container.Entities[0]!.ItemDefinition is ResourceItemDefinition;
    public Vector2 Position { get; internal set; } = position;
    public Vector2 Drift { get; internal set; } = drift;
    public long Revision { get; internal set; } = revision;
}
