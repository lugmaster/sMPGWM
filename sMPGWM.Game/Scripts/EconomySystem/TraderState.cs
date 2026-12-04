using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.EconomySystem;

public sealed class TraderState
{
    private readonly int[] _catalogue;
    private readonly long[] _stock;
    public long StationId { get; }
    public string LoadoutId { get; }
    public IReadOnlyList<int> Catalogue { get; }
    public IReadOnlyList<long> Stock { get; }
    public long StockCapacity { get; }
    public CurrencyAccount Account { get; }
    public long Revision { get; private set; }
    public long ReplenishmentIntervalTicks { get; }
    public long NextReplenishmentTick { get; private set; }
    public event Action? Changed;

    public TraderState(long stationId, string loadoutId, int[] definitionIndices, long stockCapacity,
        CurrencyAccount account, long replenishmentIntervalTicks, long nextReplenishmentTick)
    {
        if (stationId <= 0 || string.IsNullOrWhiteSpace(loadoutId) || stockCapacity <= 0 ||
            replenishmentIntervalTicks <= 0 || nextReplenishmentTick < 0)
            throw new ArgumentOutOfRangeException(nameof(stationId));
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(definitionIndices);
        _catalogue = (int[])definitionIndices.Clone();
        _stock = new long[_catalogue.Length];
        for (var index = 0; index < _catalogue.Length; index++)
        {
            if (_catalogue[index] < 0 || index > 0 && _catalogue[index] <= _catalogue[index - 1])
                throw new ArgumentException("Trader catalogue must contain sorted unique definition indices.");
            _stock[index] = stockCapacity;
        }
        Catalogue = Array.AsReadOnly(_catalogue);
        Stock = Array.AsReadOnly(_stock);
        StationId = stationId; LoadoutId = loadoutId; StockCapacity = stockCapacity; Account = account;
        ReplenishmentIntervalTicks = replenishmentIntervalTicks; NextReplenishmentTick = nextReplenishmentTick;
    }

    public int FindResource(int definitionIndex) => Array.BinarySearch(_catalogue, definitionIndex);

    public bool CanApply(long[] stock, long balance, long accountRevision, long revision)
    {
        if (stock.Length != _stock.Length || revision < Revision || revision == long.MaxValue || !Account.CanApply(balance, accountRevision)) return false;
        for (var index = 0; index < stock.Length; index++)
            if (stock[index] < 0 || stock[index] > StockCapacity || revision == Revision && stock[index] != _stock[index]) return false;
        return true;
    }

    internal void InstallReplica(long[] stock, long balance, long accountRevision, long revision)
    {
        Array.Copy(stock, _stock, _stock.Length);
        Account.InstallReplica(balance, accountRevision);
        Revision = revision;
    }

    internal void InstallStock(int index, long quantity, long revision)
    {
        _stock[index] = quantity;
        Revision = revision;
    }

    internal void Refill(long nextTick, long revision)
    {
        Array.Fill(_stock, StockCapacity);
        NextReplenishmentTick = nextTick;
        Revision = revision;
    }

    internal void Publish() => Changed?.Invoke();
}
