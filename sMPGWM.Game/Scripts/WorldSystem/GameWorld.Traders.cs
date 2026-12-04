using System.Collections.Generic;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private readonly Dictionary<long, TraderState> _traders = new();
    private TradingService? _trading;
    public IReadOnlyDictionary<long, TraderState> Traders => _traders;
    public TradingService Trading => _trading ??= new(ItemStore, GameplayDefinitions.Current.TradingPolicy);

    private void PopulateTraders()
    {
        if (!AuthoritativeItems || Universe == null || _traders.Count != 0) return;
        var traders = TraderPopulationService.Populate(ItemStore, Universe, _spaceStations, GameplayDefinitions.Current,
            CreateTraderAccount, 0);
        foreach (var trader in traders) _traders.Add(trader.StationId, trader);
    }

    internal void StepTraders(long tick)
    {
        if (!AuthoritativeItems) return;
        foreach (var trader in _traders.Values)
            if (_stationById.TryGetValue(trader.StationId, out var station) && !station.Runtime.Destroyed)
                Trading.Replenish(trader, tick);
    }

    private void ClearTraders()
    {
        foreach (var trader in _traders.Values) trader.Inventory.Dispose();
        _traders.Clear();
        _trading = null;
    }
}
