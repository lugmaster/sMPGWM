using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.EconomySystem;

public sealed class TraderState
{
    private readonly int[] _catalogue;
    private readonly ResourceItemDefinition[] _resources;
    private readonly long[] _stock;
    private readonly IReadOnlyList<long> _stockView;
    private ItemEntity?[]? _stockEntities;
    private long _stockRevision = -1;
    public long StationId { get; }
    public string LoadoutId { get; }
    public IReadOnlyList<int> Catalogue { get; }
    public InventoryController Inventory { get; }
    public IReadOnlyList<long> Stock
    {
        get
        {
            var entities = Inventory.ItemContainer.Entities;
            if (_stockRevision != Revision || !ReferenceEquals(_stockEntities, entities))
            {
                Array.Clear(_stock);
                foreach (var item in entities)
                    if (item != null)
                        for (var index = 0; index < _resources.Length; index++)
                            if (item.DefinitionId == _resources[index].Id) { _stock[index] += item.Count; break; }
                _stockEntities = entities;
                _stockRevision = Revision;
            }
            return _stockView;
        }
    }
    public long RestockTarget { get; }
    public CurrencyAccount Account { get; }
    public long Revision => Inventory.ItemContainer.Revision;
    public long ReplenishmentIntervalTicks { get; }
    public long NextReplenishmentTick { get; private set; }
    public event Action? Changed;

    public TraderState(ItemStore store, long stationId, string loadoutId, int[] definitionIndices, long restockTarget,
        CurrencyAccount account, long replenishmentIntervalTicks, long nextReplenishmentTick,
        DefinitionSet<ItemDefinition>? definitions = null)
    {
        if (stationId <= 0 || string.IsNullOrWhiteSpace(loadoutId) || restockTarget <= 0 ||
            replenishmentIntervalTicks <= 0 || nextReplenishmentTick < 0)
            throw new ArgumentOutOfRangeException(nameof(stationId));
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(definitionIndices);
        definitions ??= GameplayDefinitions.Current.Items;
        _catalogue = (int[])definitionIndices.Clone();
        _resources = new ResourceItemDefinition[_catalogue.Length];
        _stock = new long[_catalogue.Length];
        _stockView = Array.AsReadOnly(_stock);
        for (var index = 0; index < _catalogue.Length; index++)
        {
            var definition = _catalogue[index];
            if (definition < 0 || definition >= definitions.All.Count || index > 0 && definition <= _catalogue[index - 1] ||
                definitions.All[definition] is not ResourceItemDefinition resource)
                throw new ArgumentException("Trader catalogue must contain sorted unique resource definition indices.");
            _resources[index] = resource;
        }
        Catalogue = Array.AsReadOnly(_catalogue);
        Inventory = new InventoryController(store);
        try
        {
            if (!store.TryPrepareResourceRestock(Inventory.ItemContainer, _resources, restockTarget, out var initial))
                throw new ArgumentException("Trader restock target exceeds inventory capacity.");
            initial!.Install();
            Inventory.ItemContainer.Revision = 0;
        }
        catch { Inventory.Dispose(); throw; }
        StationId = stationId; LoadoutId = loadoutId; RestockTarget = restockTarget; Account = account;
        ReplenishmentIntervalTicks = replenishmentIntervalTicks; NextReplenishmentTick = nextReplenishmentTick;
    }

    public int FindResource(int definitionIndex) => Array.BinarySearch(_catalogue, definitionIndex);

    internal bool TryPrepareRestock(out ItemStore.PreparedItemChange? prepared) =>
        Inventory.ItemStore.TryPrepareResourceRestock(Inventory.ItemContainer, _resources, RestockTarget, out prepared);

    internal void SetReplenishmentDeadline(long nextTick) => NextReplenishmentTick = nextTick;
    internal void Publish() => Changed?.Invoke();
}
