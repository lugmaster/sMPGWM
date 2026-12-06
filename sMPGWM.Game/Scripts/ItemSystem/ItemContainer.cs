using System;
using System.Collections.Generic;
using sMPGWM.Scripts.UtilitySystem;

namespace sMPGWM.Scripts.ItemSystem;

/// <summary>Storage shared by inventories, equipment and chests. Only ItemSystem may change it.</summary>
public sealed class ItemContainer
{
    public const int MaxCapacity = 4096;
    public ItemContainerId Id { get; internal set; } = new(RuntimeIds.Next());
    public int Capacity => Entities.Length;
    public long Revision { get; internal set; }
    private IReadOnlyList<ItemEntityId?>? _slots;
    public IReadOnlyList<ItemEntityId?> Slots
    {
        get
        {
            if (_slots != null) return _slots;
            var ids = new ItemEntityId?[Entities.Length];
            for (var index = 0; index < ids.Length; index++) ids[index] = Entities[index]?.Id;
            return _slots = Array.AsReadOnly(ids);
        }
    }
    internal ItemEntity?[] Entities { get; private set; }
    internal ItemEntity?[] PreparationBuffer = [];
    internal ItemEntity?[] SecondaryPreparationBuffer = [];
    internal int GrowthChunk { get; }
    internal Func<int, ItemDefinition, int, bool> Accepts { get; }
    internal bool Disposed { get; set; }
    public event Action? Changed;
    // Preparation must not mutate the store; the returned install must not fail or publish.
    internal Func<ItemEntity?[], Action?>? PrepareChange { get; set; }
    internal Action? PublishDomainChange { get; set; }
    internal Func<ItemEntity?[], bool>? ValidateState { get; set; }
    internal Action<Dictionary<ItemContainer, ItemEntity?[]>, ItemContainer>? PrepareTransfer { get; set; }

    internal ItemContainer(int capacity, int growthChunk, Func<int, ItemDefinition, int, bool>? accepts)
    {
        Entities = new ItemEntity?[capacity];

        GrowthChunk = growthChunk;
        Accepts = accepts ?? ((_, _, _) => true);
    }

    internal PreparedState CapturePreparedState() => new(this, Entities, _slots, Revision);

    internal PreparedState Prepare(ItemEntity?[] entities)
    {
        var ids = new ItemEntityId?[entities.Length];
        for (var i = 0; i < entities.Length; i++) ids[i] = entities[i]?.Id;
        var slots = Array.AsReadOnly(ids);
        var revision = checked(Revision + 1);
        return new PreparedState(this, entities, slots, revision);
    }

    internal readonly struct PreparedState(ItemContainer container, ItemEntity?[] entities,
        IReadOnlyList<ItemEntityId?>? slots, long revision)
    {
        internal ItemContainer Container => container;
        internal void Install()
        {
            container.Entities = entities;
            container._slots = slots;
            container.Revision = revision;
        }
    }

    internal void Publish() => Changed?.Invoke();

    internal void Destroy()
    {
        Disposed = true;
        Entities = Array.Empty<ItemEntity?>();
        PreparationBuffer = [];
        SecondaryPreparationBuffer = [];
        _slots = Array.Empty<ItemEntityId?>();
        Changed = null;
        PrepareChange = null;
        PublishDomainChange = null;
        ValidateState = null;
        PrepareTransfer = null;
    }

    internal void Subscribe(Action handler) => Changed += handler;
    internal void Unsubscribe(Action handler) => Changed -= handler;
}
