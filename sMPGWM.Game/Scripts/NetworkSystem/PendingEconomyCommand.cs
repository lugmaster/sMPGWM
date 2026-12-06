namespace sMPGWM.Scripts.NetworkSystem;

internal readonly struct PendingEconomyCommand
{
    private readonly NetworkManager _network;
    internal int Peer { get; }
    private readonly TradeCommand _trade;
    private readonly CraftingCommand _crafting;
    private readonly StationRequestHistory<TradeCommand>? _tradeHistory;
    private readonly StationRequestHistory<CraftingCommand>? _craftingHistory;

    internal PendingEconomyCommand(NetworkManager network, int peer, TradeCommand command, StationRequestHistory<TradeCommand> history)
    {
        _network = network; Peer = peer; _trade = command; _tradeHistory = history;
    }

    internal PendingEconomyCommand(NetworkManager network, int peer, CraftingCommand command, StationRequestHistory<CraftingCommand> history)
    {
        _network = network; Peer = peer; _crafting = command; _craftingHistory = history;
    }

    internal void Execute()
    {
        if (_tradeHistory != null) _network.ExecuteTrade(Peer, _trade, _tradeHistory);
        else if (_craftingHistory != null) _network.ExecuteCrafting(Peer, _crafting, _craftingHistory);
    }
}
