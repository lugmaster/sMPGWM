using System;
using System.Collections.Generic;
using Godot;
using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private readonly Dictionary<int, StationServiceSession> _craftingSessions = new();
    private readonly Dictionary<int, StationRequestHistory<CraftingCommand>> _craftingHistories = new();
    private readonly Dictionary<int, long> _craftingOpenGenerations = new();
    private long _nextCraftingToken, _minimumCraftingToken, _nextCraftingRequest, _pendingCrafting, _craftingOpenStation;
    private long _nextCraftingOpen, _craftingOpenGeneration;
    private CraftingCommand _pendingCraftingCommand;
    private ulong _lastCraftingSend;
    private (CraftingView View, HashSet<long> Identities)? _deferredCraftingView;
    private CraftingView? _craftingReceivedView;
    private bool _craftingResyncPending;
    public CraftingView? CurrentCrafting { get; private set; }
    public bool CraftingPending => _pendingCrafting != 0;
    public string CraftingFeedback { get; private set; } = "";
    public CraftingCommandOutcome CraftingOutcome { get; private set; }
    internal CraftingAction? CompletedCraftingAction { get; private set; }
    public event Action? CraftingChanged;

    // TEST-SUPPORT: CRAFTING-STATE-DELIVERY-1
    // Tests: sMPGWM.Tests.NetworkSystem.CraftingSessionSafetyTests
    // Tests: sMPGWM.Tests.NetworkSystem.StationTransactionNetworkTests
    internal Func<int, long, string, Array, Error>? CraftingStateSender { get; set; }

    public void OpenCrafting(long station)
    {
        _craftingReceivedView = null;
        _craftingResyncPending = false;
        _deferredCraftingView = null;
        if (_stopped || SynchronizationCoordinator == null ||
            GameWorld.LocalParticipant is not { ControlledShip: { } ship } owner) return;
        if (CurrentCrafting != null) _minimumCraftingToken = checked(CurrentCrafting.Token + 1);
        CurrentCrafting = null;
        _craftingOpenStation = station;
        _craftingOpenGeneration = checked(++_nextCraftingOpen);
        CraftingOutcome = CraftingCommandOutcome.None;
        CompletedCraftingAction = null;
        CraftingFeedback = "Loading production...";
        if (IsHost()) OpenCraftingFor(1, SynchronizationCoordinator.SessionWireIdentity,
            GetNetworkEntityIndex(ship.EntityId), owner.ControlGeneration, station, _craftingOpenGeneration);
        else if (RpcId(1, nameof(ReceiveOpenCrafting), SynchronizationCoordinator.SessionWireIdentity,
                     GetNetworkEntityIndex(ship.EntityId), owner.ControlGeneration, station, _craftingOpenGeneration) != Error.Ok)
        {
            _craftingOpenStation = 0;
            _craftingOpenGeneration = 0;
            CraftingFeedback = "Production could not be opened.";
        }
        NotifyCraftingChanged();
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveOpenCrafting(string epoch, int entity, long generation, long station, long openGeneration) =>
        OpenCraftingFor(Multiplayer.GetRemoteSenderId(), epoch, entity, generation, station, openGeneration);

    private void OpenCraftingFor(int peer, string epoch, int entity, long generation, long station, long openGeneration)
    {
        if (!IsHost() || SynchronizationCoordinator?.SessionWireIdentity != epoch ||
            openGeneration is <= 0 or long.MaxValue ||
            !StationAccess(peer, entity, generation, station, out var owner) ||
            !GameWorld.TryGetSpaceStation(station, out var target) || target.Definition.CraftingRecipeIndices.Count == 0) return;
        if (_craftingOpenGenerations.TryGetValue(peer, out var previous) && openGeneration <= previous)
        {
            if (openGeneration == previous && _craftingSessions.TryGetValue(peer, out var current) &&
                current.OpenGeneration == openGeneration && current.Entity == entity &&
                current.Generation == generation && current.Station == station)
                SendCraftingState(peer, 0, "");
            return;
        }
        GameWorld.Crafting.GetOrCreate(station, owner.Account!);
        _craftingOpenGenerations[peer] = openGeneration;
        _craftingSessions[peer] = new(entity, generation, station, checked(++_nextCraftingToken),
            owner.ControlledShip!.Docking.Revision, openGeneration);
        SendCraftingState(peer, 0, "");
    }

    public void CloseCrafting()
    {
        _craftingReceivedView = null;
        _craftingResyncPending = false;
        _deferredCraftingView = null;
        if (CurrentCrafting != null) _minimumCraftingToken = checked(CurrentCrafting.Token + 1);
        CurrentCrafting = null;
        _craftingOpenStation = 0;
        var openGeneration = _craftingOpenGeneration;
        _craftingOpenGeneration = 0;
        if (IsHost()) _craftingSessions.Remove(1);
        else if (!_stopped && SynchronizationCoordinator != null)
            RpcId(1, nameof(ReceiveCloseCrafting), SynchronizationCoordinator.SessionWireIdentity, openGeneration);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveCloseCrafting(string epoch, long openGeneration)
    {
        if (IsHost() && SynchronizationCoordinator?.SessionWireIdentity == epoch)
            CloseCraftingFor(Multiplayer.GetRemoteSenderId(), openGeneration);
    }

    private void CloseCraftingFor(int peer, long openGeneration)
    {
        if (_craftingSessions.TryGetValue(peer, out var session) && session.OpenGeneration == openGeneration)
            _craftingSessions.Remove(peer);
    }

    public bool RequestCraft(int recipeIndex, long executions, bool craftSubcomponents = false) => executions is > 0 and <= int.MaxValue &&
        RequestCraftingCommand(CraftingAction.Enqueue, recipeIndex, 0, (int)executions, -1, craftSubcomponents);

    public bool RequestCancelCrafting(int recipeIndex) => RequestCraftingCommand(CraftingAction.CancelRecipe, recipeIndex, 0, 0, -1, false);

    public bool RequestCancelAllCrafting() => RequestCraftingCommand(CraftingAction.CancelAll, -1, 0, 0, -1, false);

    public bool RequestCraftingPickupAll() => RequestCraftingCommand(CraftingAction.PickupAll, -1, 0, 0, -1, false);

    public bool RequestCraftingPickup(ItemEntityId item, int quantity, int destinationSlot = -1) =>
        item.Value is > 0 and < long.MaxValue && RequestCraftingCommand(CraftingAction.Pickup, -1, (long)item.Value, quantity, destinationSlot, false);

    private bool RequestCraftingCommand(CraftingAction action, int recipe, long source, int quantity, int destination, bool craftSubcomponents)
    {
        if (_stopped || CraftingPending || CurrentCrafting is not { } view || SynchronizationCoordinator == null ||
            GameWorld.LocalParticipant is not { ControlledShip: { } ship, Account: { } account } owner) return false;
        var command = new CraftingCommand(SynchronizationCoordinator.SessionWireIdentity, GetNetworkEntityIndex(ship.EntityId),
            owner.ControlGeneration, view.Token, checked(++_nextCraftingRequest), action, view.Station, recipe, source, quantity,
            account.Revision, ship.InventorySyncRevision, view.Revision, destination, craftSubcomponents);
        using var payload = CraftingCommandCodec.Encode(command);
        if (!CraftingCommandCodec.TryDecode(payload, out _)) return false;
        _pendingCrafting = command.Request;
        _pendingCraftingCommand = command;
        _lastCraftingSend = Time.GetTicksMsec();
        CraftingFeedback = "Processing...";
        CraftingOutcome = CraftingCommandOutcome.None;
        CompletedCraftingAction = null;
        if (IsHost()) HandleCrafting(1, payload);
        else if (RpcId(1, nameof(ReceiveCrafting), payload) != Error.Ok)
        { _pendingCrafting = 0; CraftingFeedback = "Crafting request could not be sent."; }
        NotifyCraftingChanged();
        return _pendingCrafting != 0;
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveCrafting(Array payload) => HandleCrafting(Multiplayer.GetRemoteSenderId(), payload);

    private void HandleCrafting(int peer, Array payload)
    {
        if (!IsHost() || !MovementReady(peer) || !CraftingCommandCodec.TryDecode(payload, out var command) ||
            command.Epoch != SynchronizationCoordinator?.SessionWireIdentity) return;
        if (!_craftingHistories.TryGetValue(peer, out var history)) _craftingHistories.Add(peer, history = new());
        switch (history.Admit(command.Request, command))
        {
            case StationRequestAdmission.Replay: SendCraftingState(peer, command.Request, history.Result, history.Succeeded ? CraftingCommandOutcome.Succeeded : CraftingCommandOutcome.Rejected); return;
            case StationRequestAdmission.Conflict: SendCraftingState(peer, command.Request, "Request identity was already used."); return;
            case StationRequestAdmission.Pending: SendCraftingState(peer, command.Request, "Another station request is pending."); return;
            case StationRequestAdmission.Ignore: return;
        }
        history.OpenGeneration = _craftingSessions.TryGetValue(peer, out var session) && session.Token == command.Token
            ? session.OpenGeneration : 0;
        if (!GameplaySimulation.QueueEconomyTransaction(new PendingEconomyCommand(this, peer, command, history)))
            CompleteCrafting(peer, command, history, "Transaction queue is full.");
    }

    internal void ExecuteCrafting(int peer, CraftingCommand command, StationRequestHistory<CraftingCommand> history)
    {
        if (!_craftingHistories.TryGetValue(peer, out var current) || !ReferenceEquals(current, history)) return;
        if (!_craftingSessions.TryGetValue(peer, out var session) || session.Token != command.Token ||
            session.Entity != command.Ship || session.Generation != command.Generation || session.Station != command.Station ||
            !StationAccess(peer, command.Ship, command.Generation, command.Station, out var owner) ||
            owner.ControlledShip!.Docking.Revision != session.DockingRevision ||
            !GameWorld.TryGetSpaceStation(command.Station, out var station) ||
            !GameWorld.Crafting.TryGet(command.Station, owner.Account!.RuntimeId, out var queue))
        { CompleteCrafting(peer, command, history, "Crafting access lost."); return; }
        var cargo = owner.ControlledShip.InventoryController.ItemContainer;
        if (command.AccountRevision != owner.Account.Revision || command.InventoryRevision != owner.ControlledShip.InventorySyncRevision ||
            command.CraftingRevision != queue.Revision)
        { CompleteCrafting(peer, command, history, "State changed. Please try again."); return; }
        void Committed() => CompleteCrafting(peer, command, history, command.Action switch
        {
            CraftingAction.Enqueue => "Production queued.",
            CraftingAction.CancelRecipe => "Selected production canceled.",
            CraftingAction.CancelAll => "All production canceled.",
            _ => "Items collected."
        }, CraftingCommandOutcome.Succeeded);
        CraftingResult result;
        if (command.Action == CraftingAction.Enqueue)
        {
            var recipes = GameplayDefinitions.Current.CraftingRecipes.All;
            if (command.Recipe < 0 || command.Recipe >= recipes.Count)
            { CompleteCrafting(peer, command, history, "Unknown recipe."); return; }
            var recipe = recipes[command.Recipe];
            if (!station.Definition.AllowsCraftingRecipe(command.Recipe)) { CompleteCrafting(peer, command, history, "Recipe is unavailable at this station."); return; }
            result = GameWorld.Crafting.Enqueue(queue, cargo, recipe, command.Quantity,
                Math.Max(0, GameplaySimulation.TransactionTick), Committed, station.Definition.CraftingDependencies, command.CraftSubcomponents);
        }
        else if (command.Action == CraftingAction.CancelRecipe)
        {
            var recipes = GameplayDefinitions.Current.CraftingRecipes.All;
            if (command.Recipe < 0 || command.Recipe >= recipes.Count || !station.Definition.AllowsCraftingRecipe(command.Recipe))
            { CompleteCrafting(peer, command, history, "Recipe is unavailable at this station."); return; }
            result = GameWorld.Crafting.CancelRecipe(queue, cargo, recipes[command.Recipe].Id,
                Math.Max(0, GameplaySimulation.TransactionTick), Committed);
        }
        else if (command.Action == CraftingAction.CancelAll)
            result = GameWorld.Crafting.CancelAll(queue, cargo, Math.Max(0, GameplaySimulation.TransactionTick), Committed);
        else if (command.Action == CraftingAction.PickupAll)
            result = GameWorld.Crafting.PickupAll(queue, cargo, Committed);
        else result = GameWorld.Crafting.Pickup(queue, cargo, ItemEntityId.FromNetwork(command.SourceItem),
            command.Quantity, command.DestinationSlot, Committed);
        if (result != CraftingResult.Success) CompleteCrafting(peer, command, history,
            result == CraftingResult.CapacityExceeded && command.Action is CraftingAction.Pickup or CraftingAction.PickupAll
                ? "Not enough space." : result.ToString());
    }

    private void CompleteCrafting(int peer, CraftingCommand command, StationRequestHistory<CraftingCommand> history, string feedback,
        CraftingCommandOutcome outcome = CraftingCommandOutcome.Rejected)
    {
        if (!_craftingHistories.TryGetValue(peer, out var current) || !ReferenceEquals(current, history)) return;
        history.Completed = true;
        history.Result = feedback;
        history.Succeeded = outcome == CraftingCommandOutcome.Succeeded;
        SendCraftingState(peer, command.Request, feedback, outcome);
    }

    private void SendCraftingState(int peer, long request, string feedback, CraftingCommandOutcome outcome = CraftingCommandOutcome.None)
    {
        if (!GameWorld.Players.TryGetValue(peer, out var owner) || owner.Account is not { } account ||
            owner.ControlledShip is not { } ship || SynchronizationCoordinator == null) return;
        _craftingSessions.TryGetValue(peer, out var session);
        CraftingQueueState? queue = null;
        if (session != null && StationAccess(peer, session.Entity, session.Generation, session.Station, out _) &&
            ship.Docking.Revision == session.DockingRevision)
            GameWorld.Crafting.TryGet(session.Station, account.RuntimeId, out queue);
        else { _craftingSessions.Remove(peer); session = null; }
        var openGeneration = session?.OpenGeneration ??
            (request != 0 && _craftingHistories.TryGetValue(peer, out var history) && history.Command.Request == request
                ? history.OpenGeneration : _craftingOpenGenerations.GetValueOrDefault(peer));
        using var items = StationItemCodec.EncodeItems(owner, GetNetworkEntityIndex(ship.EntityId));
        using var state = CraftingStateCodec.Encode(queue, session?.Token ?? 0,
            Math.Max(0, Math.Max(SynchronizationCoordinator.CompletedTick, GameplaySimulation.TransactionTick)), account, items, openGeneration, outcome);
        // TEST-SUPPORT: CRAFTING-STATE-DELIVERY-2
        // Tests: sMPGWM.Tests.NetworkSystem.CraftingSessionSafetyTests
        // Tests: sMPGWM.Tests.NetworkSystem.StationTransactionNetworkTests
        if (CraftingStateSender is { } send)
        {
            if (send(peer, request, feedback, state) != Error.Ok) return;
        }
        else if (peer == 1) ApplyCraftingState(request, feedback, state, true);
        else if (RpcId(peer, nameof(ReceiveCraftingState), SynchronizationCoordinator.SessionWireIdentity,
                     request, feedback, state) != Error.Ok) return;
        if (peer != 1)
            _publishedItemRevisions[peer] = (owner.ControlGeneration, ship.InventorySyncRevision, ship.EquipmentSyncRevision);
        if (session != null)
        {
            session.PublishedRevision = queue?.Revision ?? -1;
            session.PublishedWalletRevision = account.Revision;
            session.PublishedInventoryRevision = ship.InventorySyncRevision;
            session.PublishedEquipmentRevision = ship.EquipmentSyncRevision;
            session.PublishedCraftingView = queue == null ? null : CraftingDeltaCodec.Capture(queue, session.Token,
                Math.Max(0, Math.Max(SynchronizationCoordinator.CompletedTick, GameplaySimulation.TransactionTick)));
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveCraftingState(string epoch, long request, string feedback, Array state)
    {
        if (IsHostMessage() && SynchronizationCoordinator?.SessionWireIdentity == epoch)
            ApplyCraftingState(request, feedback, state, false);
    }

    private void ApplyCraftingState(long request, string feedback, Array state, bool local)
    {
        if (GameWorld.LocalParticipant is not { Account: { } account, ControlledShip: { } ship } owner ||
            !CraftingStateCodec.TryDecode(state, out var view, out var accountId, out var balance, out var walletRevision) ||
            accountId != account.RuntimeId || !account.CanApply(balance, walletRevision)) return;
        var currentOpen = _craftingOpenGeneration != 0 && state[CraftingStateCodec.OpenGeneration].AsInt64() == _craftingOpenGeneration;
        if (currentOpen && view != null && CurrentCrafting is { } previous && !CraftingStateCodec.IsConsistent(previous, view)) return;
        using var items = state[CraftingStateCodec.Items].AsGodotArray();
        void Install()
        {
            if (!local) account.InstallReplica(balance, walletRevision);
            if (currentOpen)
                CurrentCrafting = view != null && view.Token >= _minimumCraftingToken && _craftingOpenStation == view.Station &&
                    ship.Docking.IsDocked && ship.Docking.StationId == view.Station ? view : null;
        }
        if (local) Install();
        else
        {
            if (ResolveNetworkEntity(items[2].AsInt32()) != ship.EntityId) return;
            items[2] = ship.EntityId;
            if (!ItemSnapshotCodec.Apply(items, owner, Install)) return;
        }
        var completesPending = request != 0 && request == _pendingCrafting;
        if (currentOpen)
        {
            _craftingReceivedView = view;
            _craftingResyncPending = false;
        }
        if (completesPending) _pendingCrafting = 0;
        FlushCraftingView();
        var traderChanged = FlushTraderView();
        if (currentOpen && !CraftingPending || completesPending)
        {
            CraftingFeedback = feedback;
            CraftingOutcome = (CraftingCommandOutcome)state[CraftingStateCodec.Outcome].AsInt32();
            CompletedCraftingAction = completesPending ? _pendingCraftingCommand.Action : null;
        }
        NotifyCraftingChanged();
        if (traderChanged) NotifyTradingChanged();
    }

    private void PublishCrafting()
    {
        Span<int> recipients = stackalloc int[64];
        var count = 0;
        foreach (var (peer, session) in _craftingSessions)
        {
            if (!StationAccess(peer, session.Entity, session.Generation, session.Station, out var owner) ||
                owner.ControlledShip!.Docking.Revision != session.DockingRevision ||
                !GameWorld.Crafting.TryGet(session.Station, owner.Account!.RuntimeId, out var queue) ||
                queue.Revision != session.PublishedRevision || owner.Account.Revision != session.PublishedWalletRevision ||
                owner.ControlledShip.InventorySyncRevision != session.PublishedInventoryRevision ||
                owner.ControlledShip.EquipmentSyncRevision != session.PublishedEquipmentRevision)
                recipients[count++] = peer;
        }
        for (var index = 0; index < count; index++) SendCraftingUpdate(recipients[index]);
    }

    private void SendCraftingUpdate(int peer)
    {
        if (!_craftingSessions.TryGetValue(peer, out var session) || session.PublishedCraftingView == null ||
            !StationAccess(peer, session.Entity, session.Generation, session.Station, out var owner) ||
            owner.ControlledShip!.Docking.Revision != session.DockingRevision ||
            owner.Account!.Revision != session.PublishedWalletRevision ||
            owner.ControlledShip.InventorySyncRevision != session.PublishedInventoryRevision ||
            owner.ControlledShip.EquipmentSyncRevision != session.PublishedEquipmentRevision ||
            !GameWorld.Crafting.TryGet(session.Station, owner.Account.RuntimeId, out var queue))
        {
            SendCraftingState(peer, 0, "");
            return;
        }
        var next = CraftingDeltaCodec.Capture(queue, session.Token,
            Math.Max(0, Math.Max(SynchronizationCoordinator!.CompletedTick, GameplaySimulation.TransactionTick)));
        using var state = CraftingDeltaCodec.Encode(session.PublishedCraftingView, next);
        if (peer == 1) ApplyCraftingView(session.OpenGeneration, state);
        else if (RpcId(peer, nameof(ReceiveCraftingView), SynchronizationCoordinator.SessionWireIdentity,
                     session.OpenGeneration, state) != Error.Ok) return;
        session.PublishedRevision = queue.Revision;
        session.PublishedCraftingView = next;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveCraftingView(string epoch, long openGeneration, Array state)
    {
        if (IsHostMessage() && epoch == SynchronizationCoordinator?.SessionWireIdentity)
            ApplyCraftingView(openGeneration, state);
    }

    private void ApplyCraftingView(long openGeneration, Array state)
    {
        if (_craftingOpenGeneration == 0 || openGeneration != _craftingOpenGeneration ||
            CurrentCrafting is not { } previous) return;
        var baseline = _craftingReceivedView ?? previous;
        if (!CraftingDeltaCodec.MatchesBaseline(state, baseline))
        {
            RequestCraftingResync();
            return;
        }
        if (!CraftingDeltaCodec.TryDecode(state, baseline, out var view, out var identities) || view == null ||
            view.Station != previous.Station || view.Token != previous.Token ||
            !CraftingStateCodec.IsConsistent(previous, view)) return;
        _craftingReceivedView = view;
        if (CraftingPending || TradePending)
        {
            if (_deferredCraftingView is not { } deferred || CraftingStateCodec.IsConsistent(deferred.View, view))
                _deferredCraftingView = (view, identities);
            return;
        }
        if (TryInstallCraftingView(view, identities)) NotifyCraftingChanged();
    }

    private void RequestCraftingResync()
    {
        if (_craftingResyncPending || SynchronizationCoordinator == null || CurrentCrafting == null) return;
        _craftingResyncPending = true;
        if (IsHost()) SendCraftingState(1, 0, "");
        else if (RpcId(1, nameof(ReceiveCraftingResync), SynchronizationCoordinator.SessionWireIdentity,
                     _craftingOpenGeneration, CurrentCrafting.Token) != Error.Ok) _craftingResyncPending = false;
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveCraftingResync(string epoch, long openGeneration, long token)
    {
        var peer = Multiplayer.GetRemoteSenderId();
        if (IsHost() && epoch == SynchronizationCoordinator?.SessionWireIdentity &&
            _craftingSessions.TryGetValue(peer, out var session) && session.OpenGeneration == openGeneration && session.Token == token)
            SendCraftingState(peer, 0, "");
    }

    private bool TryInstallCraftingView(CraftingView view, HashSet<long> identities)
    {
        if (CurrentCrafting is not { } previous ||
            GameWorld.LocalParticipant?.ControlledShip is not { } ship || !ship.Docking.IsDocked ||
            view.Station != ship.Docking.StationId || view.Station != previous.Station || view.Token != previous.Token ||
            !CraftingStateCodec.IsConsistent(previous, view)) return false;
        foreach (var item in ship.InventoryController.InventorySnapshot.Slots)
            if (item != null && identities.Contains((long)item.Id.Value)) return false;
        foreach (var item in ship.EquipmentController.EquipmentSnapshot.Slots)
            if (item != null && identities.Contains((long)item.Id.Value)) return false;
        CurrentCrafting = view;
        if (_craftingReceivedView == null || CraftingStateCodec.IsConsistent(_craftingReceivedView, view))
            _craftingReceivedView = view;
        return true;
    }

    private bool FlushCraftingView()
    {
        if (CraftingPending || TradePending || _deferredCraftingView is not { } deferred) return false;
        _deferredCraftingView = null;
        return TryInstallCraftingView(deferred.View, deferred.Identities);
    }

    private void MaintainCraftingRequest(ulong now)
    {
        if (IsHost() || !CraftingPending || now - _lastCraftingSend < 2000 || _clientJoin.Phase != ClientJoinPhase.Ready) return;
        _lastCraftingSend = now;
        using var payload = CraftingCommandCodec.Encode(_pendingCraftingCommand);
        RpcId(1, nameof(ReceiveCrafting), payload);
    }

    private void NotifyCraftingChanged()
    {
        if (CraftingChanged == null) return;
        foreach (Action observer in CraftingChanged.GetInvocationList())
            try { observer(); }
            catch (Exception exception) { Log.Error("Crafting presentation failed.", exception); }
    }

    private void RemoveCraftingPeer(int peer)
    { _craftingSessions.Remove(peer); _craftingHistories.Remove(peer); _craftingOpenGenerations.Remove(peer); }

    private void ClearCraftingNetwork()
    {
        _craftingReceivedView = null;
        _craftingResyncPending = false;
        _craftingSessions.Clear(); _craftingHistories.Clear(); _craftingOpenGenerations.Clear();
        _deferredCraftingView = null; CraftingOutcome = CraftingCommandOutcome.None; CompletedCraftingAction = null; CurrentCrafting = null; _pendingCrafting = 0; _craftingOpenStation = 0; _craftingOpenGeneration = 0; CraftingChanged = null;
    }

}
