using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem.NetworkInternal;
using sMPGWM.Scripts.WorldSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private const long TradingSessionDuration = 3600;
    private string _economyWorld = "";
    private bool _hasWalletBaseline;
    private readonly Dictionary<int, string> _issuedCredentials = new();
    private readonly Dictionary<int, StationServiceSession> _tradingSessions = new();
    private readonly Dictionary<int, StationRequestHistory<TradeCommand>> _tradeHistories = new();
    private readonly Dictionary<int, long> _tradingOpenGenerations = new();
    private long _nextTradingOpen, _tradingOpenGeneration, _tradingOpenStation;
    private long _nextTradingToken;
    private long _minimumTradingToken;
    private long _nextTradeRequest;
    private long _pendingTrade;
    private TradeCommand _pendingTradeCommand;
    private (TraderView View, HashSet<long> Identities)? _deferredTraderView;
    private ulong _lastTradeSend;
    public bool TradePending => _pendingTrade != 0;
    public TraderView? CurrentTrader { get; private set; }
    public string TradeFeedback { get; private set; } = "";
    public event Action? TradingChanged;

    // TEST-SUPPORT: TRADING-CLOSURE-EXECUTION-GATE-1
    // Tests: sMPGWM.Tests.NetworkSystem.TradingClosureTransportScenario
    internal Func<int, TradeCommand, bool>? HoldTradeExecution { get; set; }

    // TEST-SUPPORT: TRADING-CLOSURE-REPLY-TRANSPORT-1
    // Tests: sMPGWM.Tests.NetworkSystem.TradingClosureTransportScenario
    // Tests: sMPGWM.Tests.NetworkSystem.StationTransactionNetworkTests
    internal Func<int, long, string, Array, Error>? TradingStateSender { get; set; }

    private void EnrollEconomyPlayer(int peer, string credential)
    {
        if (credential.Length > 64) throw new InvalidOperationException("Invalid reconnect credential.");
        string identity;
        if (_activeNetwork is SteamNetwork)
        {
            var steam = _activeNetwork.VerifiedSteamIdentity(peer);
            if (steam == 0) throw new InvalidOperationException("Steam identity is not verified.");
            identity = "steam:" + steam;
        }
        else if (peer == 1) identity = "local-host";
        else
        {
            identity = GameWorld.ResolveLanAccount(credential, out var issued);
            _issuedCredentials[peer] = issued;
        }
        GameWorld.EnrollPlayer(peer, identity);
    }

    private bool SendWallet(int peer)
    {
        if (!GameWorld.Players.TryGetValue(peer, out var player) || player.Account is not { } account) return false;
        return RpcId(peer, nameof(ReceiveWallet), SynchronizationCoordinator!.SessionWireIdentity,
            GameWorld.EconomyWorldIdentity, _issuedCredentials.GetValueOrDefault(peer, ""),
            account.RuntimeId, account.Balance, account.Revision) == Error.Ok;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveWallet(string epoch, string world, string credential, long accountId, long balance, long revision)
    {
        if (!IsHostMessage() || SynchronizationCoordinator?.SessionWireIdentity != epoch || world != _economyWorld ||
            GameWorld.LocalParticipant is not { } player || accountId <= 0 || accountId == long.MaxValue ||
            balance < 0 || revision < 0 || revision == long.MaxValue || credential.Length is not (0 or 64)) return;
        if (player.Account == null) player.Account = new CurrencyAccount(accountId, balance);
        if (player.Account.RuntimeId != accountId || !player.Account.CanApply(balance, revision)) return;
        player.Account.InstallReplica(balance, revision);
        if (credential.Length != 0) LanReconnectCredentials.Remember(world, credential);
        _hasWalletBaseline = true;
        TryConfirmSpawnReady();
    }

    public void OpenTrading(long station)
    {
        if (_stopped || SynchronizationCoordinator == null ||
            GameWorld.LocalParticipant is not { ControlledShip: { } ship } owner) return;
        _deferredTraderView = null;
        if (CurrentTrader != null) _minimumTradingToken = checked(CurrentTrader.Token + 1);
        CurrentTrader = null;
        TradeFeedback = "Loading offers...";
        _tradingOpenStation = station;
        _tradingOpenGeneration = checked(++_nextTradingOpen);
        if (IsHost()) OpenTradingFor(1, SynchronizationCoordinator.SessionWireIdentity, GetNetworkEntityIndex(ship.EntityId), owner.ControlGeneration, station, _tradingOpenGeneration);
        else RpcId(1, nameof(ReceiveOpenTrading), SynchronizationCoordinator.SessionWireIdentity, GetNetworkEntityIndex(ship.EntityId), owner.ControlGeneration, station, _tradingOpenGeneration);
        NotifyTradingChanged();
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveOpenTrading(string epoch, int entity, long generation, long station, long openGeneration) =>
        OpenTradingFor(Multiplayer.GetRemoteSenderId(), epoch, entity, generation, station, openGeneration);

    private bool StationAccess(int peer, int entity, long generation, long station, out PlayerSession owner)
    {
        owner = null!;
        return MovementReady(peer) && GameWorld.Players.TryGetValue(peer, out owner!) && owner.Account != null &&
            owner.ControlGeneration == generation && owner.ControlledShip is { } ship &&
            ResolveNetworkEntity(entity) == ship.EntityId && ship.ShipRuntime.IsAlive && ship.Docking.IsDocked &&
            ship.Docking.StationId == station && GameWorld.TryGetSpaceStation(station, out var target) && !target.Runtime.Destroyed;
    }

    private void OpenTradingFor(int peer, string epoch, int entity, long generation, long station, long openGeneration)
    {
        if (!IsHost() || SynchronizationCoordinator?.SessionWireIdentity != epoch ||
            openGeneration is <= 0 or long.MaxValue ||
            !StationAccess(peer, entity, generation, station, out _) || !GameWorld.Traders.ContainsKey(station)) return;
        if (_tradingOpenGenerations.TryGetValue(peer, out var previous) && openGeneration <= previous)
        {
            if (openGeneration == previous && _tradingSessions.TryGetValue(peer, out var current) &&
                current.OpenGeneration == openGeneration && current.Entity == entity &&
                current.Generation == generation && current.Station == station)
                SendTradingState(peer, 0, "");
            return;
        }
        _tradingOpenGenerations[peer] = openGeneration;
        var session = new StationServiceSession(entity, generation, station, checked(++_nextTradingToken),
            GameWorld.Players[peer].ControlledShip!.Docking.Revision, openGeneration,
            checked(Math.Max(0, SynchronizationCoordinator.CompletedTick) + TradingSessionDuration));
        _tradingSessions[peer] = session;
        SendTradingState(peer, 0, "");
    }

    public void CloseTrading()
    {
        _deferredTraderView = null;
        if (CurrentTrader != null) _minimumTradingToken = checked(CurrentTrader.Token + 1);
        CurrentTrader = null;
        _tradingOpenStation = 0;
        var openGeneration = _tradingOpenGeneration;
        _tradingOpenGeneration = 0;
        if (IsHost()) _tradingSessions.Remove(1);
        else if (!_stopped && SynchronizationCoordinator != null)
            RpcId(1, nameof(ReceiveCloseTrading), SynchronizationCoordinator.SessionWireIdentity, openGeneration);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveCloseTrading(string epoch, long openGeneration)
    {
        if (IsHost() && SynchronizationCoordinator?.SessionWireIdentity == epoch)
            CloseTradingFor(Multiplayer.GetRemoteSenderId(), openGeneration);
    }

    private void CloseTradingFor(int peer, long openGeneration)
    {
        if (_tradingSessions.TryGetValue(peer, out var session) && session.OpenGeneration == openGeneration)
            _tradingSessions.Remove(peer);
    }

    public bool RequestTrade(int definition, ItemEntityId sourceItem, long quantity, bool purchase, int destinationSlot = -1) =>
        RequestTradeCommand(definition, sourceItem, quantity, purchase ? TradeAction.Purchase : TradeAction.Sale, destinationSlot, null);

    public bool RequestTraderTransfer(ItemEntityId source, int destinationSlot, ItemEntityId? target, int quantity)
    {
        if (CurrentTrader is not { } trader) return false;
        foreach (var item in trader.InventorySnapshot.Slots)
        {
            if (item?.Id != source) continue;
            return RequestTradeCommand(GameplayDefinitions.Current.Items.GetIndexById(item.DefinitionId), source, quantity,
                TradeAction.RearrangeTrader, destinationSlot, target);
        }
        return false;
    }

    private bool RequestTradeCommand(int definition, ItemEntityId sourceItem, long quantity, TradeAction action,
        int destinationSlot, ItemEntityId? target)
    {
        if (_stopped || TradePending || CurrentTrader is not { } trader || quantity is <= 0 or > int.MaxValue ||
            sourceItem.Value == 0 || sourceItem.Value >= long.MaxValue || destinationSlot < -1 || destinationSlot >= ItemContainer.MaxCapacity ||
            GameWorld.LocalParticipant is not { ControlledShip: { } ship, Account: { } account } owner || SynchronizationCoordinator == null) return false;
        var command = new TradeCommand(SynchronizationCoordinator.SessionWireIdentity, GetNetworkEntityIndex(ship.EntityId),
            owner.ControlGeneration, trader.Token, checked(++_nextTradeRequest), action, trader.Station,
            definition, (long)sourceItem.Value, quantity, account.Revision, ship.InventorySyncRevision, trader.Revision,
            destinationSlot, target.HasValue ? checked((long)target.Value.Value) : 0);
        _pendingTrade = command.Request;
        _pendingTradeCommand = command;
        _lastTradeSend = Time.GetTicksMsec();
        TradeFeedback = "Trading...";
        using var payload = TradeCommandCodec.Encode(command);
        if (IsHost()) HandleTrade(1, payload);
        else if (RpcId(1, nameof(ReceiveTrade), payload) != Error.Ok)
        { _pendingTrade = 0; TradeFeedback = "Trade request could not be sent."; }
        NotifyTradingChanged();
        return _pendingTrade != 0;
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveTrade(Array payload) => HandleTrade(Multiplayer.GetRemoteSenderId(), payload);

    private void HandleTrade(int peer, Array payload)
    {
        if (!IsHost() || !MovementReady(peer) || !TradeCommandCodec.TryDecode(payload, out var command) ||
            command.Epoch != SynchronizationCoordinator?.SessionWireIdentity) return;
        if (!_tradeHistories.TryGetValue(peer, out var history)) _tradeHistories.Add(peer, history = new());
        switch (history.Admit(command.Request, command))
        {
            case StationRequestAdmission.Replay: SendTradingState(peer, command.Request, history.Result); return;
            case StationRequestAdmission.Conflict: SendTradingState(peer, command.Request, "Request identity was already used."); return;
            case StationRequestAdmission.Pending: SendTradingState(peer, command.Request, "Another station request is pending."); return;
            case StationRequestAdmission.Ignore: return;
        }
        history.OpenGeneration = _tradingSessions.TryGetValue(peer, out var session) && session.Token == command.Token
            ? session.OpenGeneration : 0;
        if (!GameplaySimulation.QueueEconomyTransaction(new PendingEconomyCommand(this, peer, command, history)))
            CompleteTrade(peer, command, history, "Trade queue is full.");
    }

    internal void ExecuteTrade(int peer, TradeCommand command, StationRequestHistory<TradeCommand> history)
    {
        if (!_tradeHistories.TryGetValue(peer, out var current) || !ReferenceEquals(current, history)) return;
        // TEST-SUPPORT: TRADING-CLOSURE-QUEUED-EXECUTION-1
        // Tests: sMPGWM.Tests.NetworkSystem.TradingClosureTransportScenario
        if (HoldTradeExecution?.Invoke(peer, command) == true)
        {
            if (!GameplaySimulation.QueueEconomyTransaction(new PendingEconomyCommand(this, peer, command, history)))
                CompleteTrade(peer, command, history, "Trade queue is full.");
            return;
        }
        if (!_tradingSessions.TryGetValue(peer, out var session) || session.Token != command.Token ||
            session.Entity != command.Ship || session.Generation != command.Generation || session.Station != command.Station ||
            SynchronizationCoordinator!.CompletedTick >= session.Deadline ||
            !StationAccess(peer, command.Ship, command.Generation, command.Station, out var owner) ||
            owner.ControlledShip!.Docking.Revision != session.DockingRevision ||
            !GameWorld.Traders.TryGetValue(command.Station, out var trader))
        { CompleteTrade(peer, command, history, "Trading access lost."); return; }
        if (command.Action == TradeAction.RearrangeTrader)
        {
            CompleteTrade(peer, command, history, RearrangeTrader(owner, trader, command));
            return;
        }
        var result = GameWorld.Trading.Execute(owner.Account!, owner.ControlledShip!.InventoryController.ItemContainer, trader,
            command.Definition, ItemEntityId.FromNetwork(command.SourceItem), command.Quantity, command.Action == TradeAction.Purchase,
            command.AccountRevision, command.InventoryRevision, command.TraderRevision, command.DestinationSlot,
            committed: _ => CompleteTrade(peer, command, history, "Trade completed."));
        if (result != TradeResult.Success) CompleteTrade(peer, command, history, result.ToString());
    }

    private string RearrangeTrader(PlayerSession owner, TraderState trader, TradeCommand command)
    {
        if (owner.Account!.Revision != command.AccountRevision || owner.ControlledShip!.InventorySyncRevision != command.InventoryRevision ||
            trader.Revision != command.TraderRevision) return TradeResult.StaleState.ToString();
        var container = trader.Inventory.ItemContainer;
        var slots = trader.Inventory.InventorySnapshot.Slots;
        var sourceSlot = -1;
        for (var index = 0; index < slots.Count; index++)
            if (slots[index]?.Id.Value == (ulong)command.SourceItem) { sourceSlot = index; break; }
        if (sourceSlot < 0 || command.DestinationSlot < 0 || command.DestinationSlot >= slots.Count) return TradeResult.StaleState.ToString();
        var source = slots[sourceSlot]!;
        var definitions = GameplayDefinitions.Current.Items.All;
        if (command.Definition < 0 || command.Definition >= definitions.Count || source.DefinitionId != definitions[command.Definition].Id)
            return TradeResult.UnknownResource.ToString();
        var revision = trader.Revision;
        TransferResult result;
        try
        {
            result = GameWorld.ItemStore.TransferItem(source.Id, new ItemLocation(container.Id, sourceSlot),
                new ItemLocation(container.Id, command.DestinationSlot), revision, revision,
                command.TargetItem == 0 ? null : ItemEntityId.FromNetwork(command.TargetItem), quantity: (int)command.Quantity);
        }
        catch (Exception) when (trader.Revision > revision)
        {
            // Publication happens after installation; a failed observer must not make a committed split replayable.
            result = TransferResult.Success;
        }
        return result switch
        {
            TransferResult.Success or TransferResult.NoChange => "Stack moved.",
            TransferResult.StaleRevision or TransferResult.StaleEntity => TradeResult.StaleState.ToString(),
            TransferResult.CapacityExceeded => "Not enough room for this stack.",
            _ => "This stack cannot be placed there."
        };
    }

    private void CompleteTrade(int peer, TradeCommand command, StationRequestHistory<TradeCommand> history, string result)
    {
        if (!_tradeHistories.TryGetValue(peer, out var current) || !ReferenceEquals(current, history)) return;
        history.Completed = true; history.Result = result;
        SendTradingState(peer, command.Request, result);
    }

    private void SendTradingState(int peer, long request, string feedback)
    {
        if (!GameWorld.Players.TryGetValue(peer, out var owner) || owner.Account is not { } account) return;
        _tradingSessions.TryGetValue(peer, out var session);
        var access = session != null && StationAccess(peer, session.Entity, session.Generation, session.Station, out _) &&
            owner.ControlledShip!.Docking.Revision == session.DockingRevision;
        if (!access)
        {
            _tradingSessions.Remove(peer);
            if (request > 0 && _tradeHistories.TryGetValue(peer, out var history) && history.Command.Request == request &&
                owner.ControlGeneration == history.Command.Generation && owner.ControlledShip is { } controlled &&
                ResolveNetworkEntity(history.Command.Ship) == controlled.EntityId)
                session = new StationServiceSession(history.Command.Ship, history.Command.Generation, history.Command.Station,
                    history.Command.Token, controlled.Docking.Revision, history.OpenGeneration);
            else session = null;
        }
        if (session == null || !GameWorld.Traders.TryGetValue(session.Station, out var trader))
        {
            if (peer == 1)
            {
                _pendingTrade = 0; CurrentTrader = null; TradeFeedback = feedback;
                var craftingChanged = FlushCraftingView();
                NotifyTradingChanged();
                if (craftingChanged) NotifyCraftingChanged();
            }
            else
            {
                SendWallet(peer);
                var generation = request != 0 && _tradeHistories.TryGetValue(peer, out var pending)
                    ? pending.OpenGeneration : _tradingOpenGenerations.GetValueOrDefault(peer);
                RpcId(peer, nameof(ReceiveTradeUnavailable), SynchronizationCoordinator!.SessionWireIdentity, request, feedback, generation);
            }
            return;
        }
        if (SynchronizationCoordinator!.CompletedTick >= session.Deadline)
            session.Deadline = checked(SynchronizationCoordinator.CompletedTick + TradingSessionDuration);
        using var items = StationItemCodec.EncodeItems(owner, session.Entity);
        using var state = TradeStateCodec.Encode(trader, session.Token, account, items, session.OpenGeneration);
        // TEST-SUPPORT: TRADING-CLOSURE-DELAYED-SEND-1
        // Tests: sMPGWM.Tests.NetworkSystem.TradingClosureTransportScenario
        // Tests: sMPGWM.Tests.NetworkSystem.StationTransactionNetworkTests
        if (TradingStateSender is { } send)
        {
            if (send(peer, request, feedback, state) != Error.Ok) return;
        }
        else if (peer == 1) ApplyTradingState(request, feedback, state, true);
        else
        {
            if (RpcId(peer, nameof(ReceiveTradingState), SynchronizationCoordinator!.SessionWireIdentity,
                    request, feedback, state) != Error.Ok) return;
            _publishedItemRevisions[peer] = (owner.ControlGeneration, owner.ControlledShip!.InventorySyncRevision,
                owner.ControlledShip.EquipmentSyncRevision);
        }
        session.PublishedRevision = trader.Revision;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveTradeUnavailable(string epoch, long request, string feedback, long openGeneration)
    {
        if (!IsHostMessage() || epoch != SynchronizationCoordinator?.SessionWireIdentity) return;
        if (request != 0 && request != _pendingTrade) return;
        if (request == _pendingTrade) _pendingTrade = 0;
        if (FlushCraftingView()) NotifyCraftingChanged();
        if (openGeneration != _tradingOpenGeneration || _tradingOpenGeneration == 0) return;
        _deferredTraderView = null;
        CurrentTrader = null; TradeFeedback = feedback; NotifyTradingChanged();
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveTradingState(string epoch, long request, string feedback, Array state)
    {
        if (IsHostMessage() && epoch == SynchronizationCoordinator?.SessionWireIdentity) ApplyTradingState(request, feedback, state, false);
    }

    private void ApplyTradingState(long request, string feedback, Array state, bool local)
    {
        if (GameWorld.LocalParticipant is not { Account: { } account } owner ||
            !TradeStateCodec.TryDecodeView(state, out var view, out var accountId, out var walletBalance, out var walletRevision) ||
            accountId != account.RuntimeId || !account.CanApply(walletBalance, walletRevision) ||
            owner.ControlledShip is not { } ship) return;
        var currentOpen = _tradingOpenGeneration != 0 && state[TradeStateCodec.OpenGeneration].AsInt64() == _tradingOpenGeneration;
        if (currentOpen && CurrentTrader is { } previous && !TradeStateCodec.IsConsistent(previous, view)) return;
        using var items = state[TradeStateCodec.Items].AsGodotArray();
        void Install()
        {
            if (!local) account.InstallReplica(walletBalance, walletRevision);
            if (currentOpen)
                CurrentTrader = view.Token >= _minimumTradingToken && _tradingOpenStation == view.Station &&
                    ship.Docking.IsDocked && ship.Docking.StationId == view.Station ? view : null;
        }
        if (local) Install();
        else
        {
            if (!StationItemCodec.DecodeItemReferences(items) || ResolveNetworkEntity(items[2].AsInt32()) != ship.EntityId) return;
            items[2] = ship.EntityId;
            if (!ItemSnapshotCodec.Apply(items, owner, Install)) return;
        }
        var completesPending = request != 0 && request == _pendingTrade;
        if (completesPending) _pendingTrade = 0;
        var craftingChanged = FlushCraftingView();
        FlushTraderView();
        if (currentOpen && !TradePending || completesPending) TradeFeedback = feedback;
        NotifyTradingChanged();
        if (craftingChanged) NotifyCraftingChanged();
    }

    private void PublishTrading()
    {
        Span<int> recipients = stackalloc int[64];
        var count = 0;
        foreach (var (peer, session) in _tradingSessions)
        {
            if (!StationAccess(peer, session.Entity, session.Generation, session.Station, out var owner) ||
                owner.ControlledShip!.Docking.Revision != session.DockingRevision)
            {
                recipients[count++] = peer;
                continue;
            }
            // Keep the access lease alive without invalidating commands already in transit.
            var tick = SynchronizationCoordinator!.CompletedTick;
            if (tick >= session.Deadline - TradingSessionDuration / 2)
                session.Deadline = checked(tick + TradingSessionDuration);
            if (GameWorld.Traders.TryGetValue(session.Station, out var trader) && trader.Revision != session.PublishedRevision)
                recipients[count++] = peer;
        }
        for (var index = 0; index < count; index++) SendTraderView(recipients[index]);
        while (GameWorld.Trading.TryDequeueCommitted(out _)) { }
    }

    private void SendTraderView(int peer)
    {
        if (!_tradingSessions.TryGetValue(peer, out var session) ||
            !StationAccess(peer, session.Entity, session.Generation, session.Station, out var owner) ||
            owner.ControlledShip!.Docking.Revision != session.DockingRevision ||
            !GameWorld.Traders.TryGetValue(session.Station, out var trader))
        {
            SendTradingState(peer, 0, "Trading access lost.");
            return;
        }
        using var state = TradeStateCodec.EncodeView(trader, session.Token);
        if (peer == 1) ApplyTraderView(state);
        else if (RpcId(peer, nameof(ReceiveTraderView), SynchronizationCoordinator!.SessionWireIdentity, state) != Error.Ok) return;
        session.PublishedRevision = trader.Revision;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveTraderView(string epoch, Array state)
    {
        if (IsHostMessage() && epoch == SynchronizationCoordinator?.SessionWireIdentity) ApplyTraderView(state);
    }

    private void ApplyTraderView(Array state)
    {
        // The terminal aggregate refreshes both participants; an observer update must not overtake it.
        if (CurrentTrader is not { } previous ||
            !TradeStateCodec.TryDecodeObserverView(state, out var view, out var identities) ||
            view.Station != previous.Station || view.Token != previous.Token ||
            !TradeStateCodec.IsConsistent(previous, view)) return;
        if (TradePending || CraftingPending)
        {
            if (_deferredTraderView is not { } deferred || TradeStateCodec.IsConsistent(deferred.View, view))
                _deferredTraderView = (view, identities);
            return;
        }
        if (!TryInstallTraderView(view, identities)) return;
        TradeFeedback = "Offers refreshed.";
        NotifyTradingChanged();
    }

    private bool TryInstallTraderView(TraderView view, HashSet<long> identities)
    {
        if (CurrentTrader is not { } previous ||
            GameWorld.LocalParticipant?.ControlledShip is not { } ship || !ship.Docking.IsDocked ||
            view.Station != ship.Docking.StationId || view.Station != previous.Station || view.Token != previous.Token ||
            !TradeStateCodec.IsConsistent(previous, view)) return false;
        foreach (var item in ship.InventoryController.InventorySnapshot.Slots)
            if (item != null && identities.Contains((long)item.Id.Value)) return false;
        foreach (var item in ship.EquipmentController.EquipmentSnapshot.Slots)
            if (item != null && identities.Contains((long)item.Id.Value)) return false;
        CurrentTrader = view;
        return true;
    }

    private bool FlushTraderView()
    {
        if (TradePending || CraftingPending || _deferredTraderView is not { } deferred) return false;
        _deferredTraderView = null;
        return TryInstallTraderView(deferred.View, deferred.Identities);
    }

    private void NotifyTradingChanged()
    {
        if (TradingChanged == null) return;
        foreach (Action observer in TradingChanged.GetInvocationList())
            try { observer(); }
            catch (Exception exception) { Log.Error("Trading presentation failed.", exception); }
    }

    private void MaintainTradeRequest(ulong now)
    {
        if (IsHost() || _pendingTrade == 0 || now - _lastTradeSend < 2000 || _clientJoin.Phase != ClientJoinPhase.Ready) return;
        _lastTradeSend = now;
        using var payload = TradeCommandCodec.Encode(_pendingTradeCommand);
        RpcId(1, nameof(ReceiveTrade), payload);
    }

    private void RemoveEconomyPeer(int peer)
    { _issuedCredentials.Remove(peer); _tradingSessions.Remove(peer); _tradeHistories.Remove(peer); _tradingOpenGenerations.Remove(peer); }
    private void ClearTrading()
    {
        _issuedCredentials.Clear(); _tradingSessions.Clear(); _tradeHistories.Clear(); _tradingOpenGenerations.Clear();
        _tradingOpenGeneration = 0; _tradingOpenStation = 0;
        CurrentTrader = null; _pendingTrade = 0; _deferredTraderView = null; _hasWalletBaseline = false; TradingChanged = null;
    }
}
