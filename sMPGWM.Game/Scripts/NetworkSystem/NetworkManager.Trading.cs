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
    private readonly Dictionary<int, TradingSession> _tradingSessions = new();
    private readonly Dictionary<int, TradeHistory> _tradeHistories = new();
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
        _deferredTraderView = null;
        if (CurrentTrader != null) _minimumTradingToken = checked(CurrentTrader.Token + 1);
        CurrentTrader = null;
        TradeFeedback = "Loading offers...";
        if (GameWorld.LocalParticipant is not { ControlledShip: { } ship } owner || SynchronizationCoordinator == null) return;
        if (IsHost()) OpenTradingFor(1, SynchronizationCoordinator.SessionWireIdentity, GetWeaponEntityIndex(ship.EntityId), owner.ControlGeneration, station);
        else RpcId(1, nameof(ReceiveOpenTrading), SynchronizationCoordinator.SessionWireIdentity, GetWeaponEntityIndex(ship.EntityId), owner.ControlGeneration, station);
        NotifyTradingChanged();
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveOpenTrading(string epoch, int entity, long generation, long station) =>
        OpenTradingFor(Multiplayer.GetRemoteSenderId(), epoch, entity, generation, station);

    private bool TradingAccess(int peer, int entity, long generation, long station, out PlayerSession owner)
    {
        owner = null!;
        return MovementReady(peer) && GameWorld.Players.TryGetValue(peer, out owner!) && owner.Account != null &&
            owner.ControlGeneration == generation && owner.ControlledShip is { } ship &&
            ResolveNetworkEntity(entity) == ship.EntityId && ship.ShipRuntime.IsAlive && ship.Docking.IsDocked &&
            ship.Docking.StationId == station && GameWorld.TryGetSpaceStation(station, out var target) && !target.Runtime.Destroyed;
    }

    private void OpenTradingFor(int peer, string epoch, int entity, long generation, long station)
    {
        if (!IsHost() || SynchronizationCoordinator?.SessionWireIdentity != epoch ||
            !TradingAccess(peer, entity, generation, station, out _) || !GameWorld.Traders.ContainsKey(station)) return;
        var session = new TradingSession(entity, generation, station, checked(++_nextTradingToken),
            checked(Math.Max(0, SynchronizationCoordinator.CompletedTick) + TradingSessionDuration),
            GameWorld.Players[peer].ControlledShip!.Docking.Revision);
        _tradingSessions[peer] = session;
        SendTradingState(peer, 0, "");
    }

    public void CloseTrading()
    {
        _deferredTraderView = null;
        CurrentTrader = null;
        if (IsHost()) _tradingSessions.Remove(1);
        else if (!_stopped && SynchronizationCoordinator != null)
            RpcId(1, nameof(ReceiveCloseTrading), SynchronizationCoordinator.SessionWireIdentity);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveCloseTrading(string epoch)
    {
        if (IsHost() && SynchronizationCoordinator?.SessionWireIdentity == epoch) _tradingSessions.Remove(Multiplayer.GetRemoteSenderId());
    }

    public bool RequestTrade(int definition, ItemEntityId sourceItem, long quantity, bool purchase, int destinationSlot = -1) =>
        RequestTradeCommand(definition, sourceItem, quantity, purchase ? TradeAction.Purchase : TradeAction.Sale, destinationSlot, null);

    public bool RequestTraderTransfer(ItemEntityId source, int destinationSlot, ItemEntityId? target, int quantity)
    {
        if (CurrentTrader is not { } trader) return false;
        foreach (var item in trader.InventorySnapshot.Slots)
        {
            if (item?.Id != source) continue;
            EnsureTradeDefinitionIndices();
            return RequestTradeCommand(_tradeDefinitionIndices[item.DefinitionId], source, quantity,
                TradeAction.RearrangeTrader, destinationSlot, target);
        }
        return false;
    }

    private static readonly Dictionary<string, int> _tradeDefinitionIndices = new(StringComparer.Ordinal);
    private static DefinitionSet<ItemDefinition>? _tradeDefinitions;
    private static void EnsureTradeDefinitionIndices()
    {
        var definitions = GameplayDefinitions.Current.Items;
        if (ReferenceEquals(definitions, _tradeDefinitions)) return;
        _tradeDefinitionIndices.Clear();
        for (var index = 0; index < definitions.All.Count; index++) _tradeDefinitionIndices.Add(definitions.All[index].Id, index);
        _tradeDefinitions = definitions;
    }

    private bool RequestTradeCommand(int definition, ItemEntityId sourceItem, long quantity, TradeAction action,
        int destinationSlot, ItemEntityId? target)
    {
        if (_stopped || TradePending || CurrentTrader is not { } trader || quantity is <= 0 or > int.MaxValue ||
            sourceItem.Value == 0 || sourceItem.Value >= long.MaxValue || destinationSlot < -1 || destinationSlot >= ItemContainer.MaxCapacity ||
            GameWorld.LocalParticipant is not { ControlledShip: { } ship, Account: { } account } owner || SynchronizationCoordinator == null) return false;
        var command = new TradeCommand(SynchronizationCoordinator.SessionWireIdentity, GetWeaponEntityIndex(ship.EntityId),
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
        if (command.Request <= history.HighWater)
        {
            if (command == history.Command && history.Completed) SendTradingState(peer, command.Request, history.Result);
            else if (command != history.Command) SendTradingState(peer, command.Request, "Request identity was already used.");
            return;
        }
        if (!history.Completed && history.HighWater != 0) { SendTradingState(peer, command.Request, "Another trade is pending."); return; }
        history.HighWater = command.Request; history.Command = command; history.Completed = false;
        if (!GameplaySimulation.QueueEconomyTransaction(() => ExecuteTrade(peer, command, history)))
            CompleteTrade(peer, command, history, "Trade queue is full.");
    }

    private void ExecuteTrade(int peer, TradeCommand command, TradeHistory history)
    {
        // TEST-SUPPORT: TRADING-CLOSURE-QUEUED-EXECUTION-1
        // Tests: sMPGWM.Tests.NetworkSystem.TradingClosureTransportScenario
        if (HoldTradeExecution?.Invoke(peer, command) == true)
        {
            if (!GameplaySimulation.QueueEconomyTransaction(() => ExecuteTrade(peer, command, history)))
                CompleteTrade(peer, command, history, "Trade queue is full.");
            return;
        }
        if (!_tradingSessions.TryGetValue(peer, out var session) || session.Token != command.Token ||
            session.Entity != command.Ship || session.Generation != command.Generation || session.Station != command.Station ||
            SynchronizationCoordinator!.CompletedTick >= session.Deadline ||
            !TradingAccess(peer, command.Ship, command.Generation, command.Station, out var owner) ||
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
            committed: _ => { history.Completed = true; history.Result = "Trade completed.";
                SendTradingState(peer, command.Request, history.Result); });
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

    private void CompleteTrade(int peer, TradeCommand command, TradeHistory history, string result)
    {
        history.Completed = true; history.Result = result;
        SendTradingState(peer, command.Request, result);
    }

    private void SendTradingState(int peer, long request, string feedback)
    {
        if (!GameWorld.Players.TryGetValue(peer, out var owner) || owner.Account is not { } account) return;
        _tradingSessions.TryGetValue(peer, out var session);
        var access = session != null && TradingAccess(peer, session.Entity, session.Generation, session.Station, out _) &&
            owner.ControlledShip!.Docking.Revision == session.DockingRevision;
        if (!access)
        {
            _tradingSessions.Remove(peer);
            if (request > 0 && _tradeHistories.TryGetValue(peer, out var history) && history.Command.Request == request &&
                owner.ControlGeneration == history.Command.Generation && owner.ControlledShip is { } controlled &&
                ResolveNetworkEntity(history.Command.Ship) == controlled.EntityId)
                session = new TradingSession(history.Command.Ship, history.Command.Generation, history.Command.Station,
                    history.Command.Token, long.MaxValue, controlled.Docking.Revision);
            else session = null;
        }
        if (session == null || !GameWorld.Traders.TryGetValue(session.Station, out var trader))
        {
            if (peer == 1) { _pendingTrade = 0; CurrentTrader = null; TradeFeedback = feedback; NotifyTradingChanged(); }
            else
            {
                SendWallet(peer);
                RpcId(peer, nameof(ReceiveTradeUnavailable), SynchronizationCoordinator!.SessionWireIdentity, request, feedback);
            }
            return;
        }
        if (SynchronizationCoordinator!.CompletedTick >= session.Deadline)
            session.Deadline = checked(SynchronizationCoordinator.CompletedTick + TradingSessionDuration);
        using var items = TradeStateCodec.EncodeItems(owner, session.Entity);
        using var state = TradeStateCodec.Encode(trader, session.Token, account, items);
        if (peer == 1) ApplyTradingState(request, feedback, state, true);
        else
        {
            // TEST-SUPPORT: TRADING-CLOSURE-DELAYED-SEND-1
            // Tests: sMPGWM.Tests.NetworkSystem.TradingClosureTransportScenario
            var result = TradingStateSender?.Invoke(peer, request, feedback, state) ??
                RpcId(peer, nameof(ReceiveTradingState), SynchronizationCoordinator!.SessionWireIdentity, request, feedback, state);
            if (result != Error.Ok) return;
            _publishedItemRevisions[peer] = (owner.ControlGeneration, owner.ControlledShip!.InventorySyncRevision,
                owner.ControlledShip.EquipmentSyncRevision);
        }
        session.PublishedRevision = trader.Revision;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveTradeUnavailable(string epoch, long request, string feedback)
    {
        if (!IsHostMessage() || epoch != SynchronizationCoordinator?.SessionWireIdentity) return;
        if (request != 0 && request != _pendingTrade) return;
        if (request == _pendingTrade) _pendingTrade = 0;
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
            view.Token < _minimumTradingToken || accountId != account.RuntimeId || !account.CanApply(walletBalance, walletRevision) ||
            owner.ControlledShip is not { } ship ||
            (!ship.Docking.IsDocked || ship.Docking.StationId != view.Station) && request != _pendingTrade ||
            CurrentTrader is { } previous && !TradeStateCodec.IsConsistent(previous, view)) return;
        using var items = state[TradeStateCodec.Items].AsGodotArray();
        void Install()
        {
            if (!local) account.InstallReplica(walletBalance, walletRevision);
            CurrentTrader = ship.Docking.IsDocked && ship.Docking.StationId == view.Station ? view : null;
        }
        if (local) Install();
        else
        {
            if (!TradeStateCodec.DecodeItemReferences(items) || ResolveNetworkEntity(items[2].AsInt32()) != ship.EntityId) return;
            items[2] = ship.EntityId;
            if (!ItemSnapshotCodec.Apply(items, owner, Install)) return;
        }
        if (request == _pendingTrade) _pendingTrade = 0;
        if (!TradePending && _deferredTraderView is { } deferred)
        {
            _deferredTraderView = null;
            TryInstallTraderView(deferred.View, deferred.Identities);
        }
        if (request != 0 || !TradePending) TradeFeedback = feedback;
        NotifyTradingChanged();
    }

    private void PublishTrading()
    {
        Span<int> recipients = stackalloc int[64];
        var count = 0;
        foreach (var (peer, session) in _tradingSessions)
        {
            if (!TradingAccess(peer, session.Entity, session.Generation, session.Station, out var owner) ||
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
            !TradingAccess(peer, session.Entity, session.Generation, session.Station, out var owner) ||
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
        if (TradePending)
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
    { _issuedCredentials.Remove(peer); _tradingSessions.Remove(peer); _tradeHistories.Remove(peer); }
    private void ClearTrading()
    {
        _issuedCredentials.Clear(); _tradingSessions.Clear(); _tradeHistories.Clear();
        CurrentTrader = null; _pendingTrade = 0; _deferredTraderView = null; _hasWalletBaseline = false; TradingChanged = null;
    }
    private sealed class TradingSession(int entity, long generation, long station, long token, long deadline, long dockingRevision)
    {
        internal readonly int Entity = entity;
        internal readonly long Generation = generation, Station = station, DockingRevision = dockingRevision;
        internal long Token = token, Deadline = deadline;
        internal long PublishedRevision = -1;
    }
    private sealed class TradeHistory
    {
        internal long HighWater;
        internal TradeCommand Command;
        internal bool Completed;
        internal string Result = "";
    }
}
