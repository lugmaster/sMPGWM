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
    private readonly Dictionary<int, CraftingSession> _craftingSessions = new();
    private readonly Dictionary<int, CraftingHistory> _craftingHistories = new();
    private readonly Dictionary<int, long> _craftingOpenGenerations = new();
    private long _nextCraftingToken, _minimumCraftingToken, _nextCraftingRequest, _pendingCrafting, _craftingOpenStation;
    private long _nextCraftingOpen, _craftingOpenGeneration;
    private CraftingCommand _pendingCraftingCommand;
    private ulong _lastCraftingSend;
    public CraftingView? CurrentCrafting { get; private set; }
    public bool CraftingPending => _pendingCrafting != 0;
    public string CraftingFeedback { get; private set; } = "";
    public event Action? CraftingChanged;

    // TEST-SUPPORT: CRAFTING-STATE-DELIVERY-1
    // Tests: sMPGWM.Tests.NetworkSystem.CraftingSessionSafetyTests
    internal Func<int, long, string, Array, Error>? CraftingStateSender { get; set; }

    public void OpenCrafting(long station)
    {
        if (_stopped || SynchronizationCoordinator == null ||
            GameWorld.LocalParticipant is not { ControlledShip: { } ship } owner) return;
        if (CurrentCrafting != null) _minimumCraftingToken = checked(CurrentCrafting.Token + 1);
        CurrentCrafting = null;
        _craftingOpenStation = station;
        _craftingOpenGeneration = checked(++_nextCraftingOpen);
        CraftingFeedback = "Loading production...";
        if (IsHost()) OpenCraftingFor(1, SynchronizationCoordinator.SessionWireIdentity,
            GetWeaponEntityIndex(ship.EntityId), owner.ControlGeneration, station, _craftingOpenGeneration);
        else if (RpcId(1, nameof(ReceiveOpenCrafting), SynchronizationCoordinator.SessionWireIdentity,
                     GetWeaponEntityIndex(ship.EntityId), owner.ControlGeneration, station, _craftingOpenGeneration) != Error.Ok)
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
            !TradingAccess(peer, entity, generation, station, out var owner) ||
            !GameWorld.TryGetSpaceStation(station, out var target) || target.Definition.CraftingRecipeIds.Count == 0) return;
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

    public bool RequestCraft(int recipeIndex, long executions) => executions is > 0 and <= int.MaxValue &&
        RequestCraftingCommand(CraftingAction.Enqueue, recipeIndex, 0, (int)executions, -1);

    public bool RequestCancelCrafting() => RequestCraftingCommand(CraftingAction.CancelPending, -1, 0, 0, -1);

    public bool RequestCraftingPickup(ItemEntityId item, int quantity, int destinationSlot = -1) =>
        item.Value is > 0 and < long.MaxValue && RequestCraftingCommand(CraftingAction.Pickup, -1, (long)item.Value, quantity, destinationSlot);

    private bool RequestCraftingCommand(CraftingAction action, int recipe, long source, int quantity, int destination)
    {
        if (_stopped || CraftingPending || CurrentCrafting is not { } view || SynchronizationCoordinator == null ||
            GameWorld.LocalParticipant is not { ControlledShip: { } ship, Account: { } account } owner) return false;
        var command = new CraftingCommand(SynchronizationCoordinator.SessionWireIdentity, GetWeaponEntityIndex(ship.EntityId),
            owner.ControlGeneration, view.Token, checked(++_nextCraftingRequest), action, view.Station, recipe, source, quantity,
            account.Revision, ship.InventorySyncRevision, view.Revision, destination);
        using var payload = CraftingCommandCodec.Encode(command);
        if (!CraftingCommandCodec.TryDecode(payload, out _)) return false;
        _pendingCrafting = command.Request;
        _pendingCraftingCommand = command;
        _lastCraftingSend = Time.GetTicksMsec();
        CraftingFeedback = "Processing...";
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
        if (command.Request <= history.HighWater)
        {
            if (command == history.Command && history.Completed) SendCraftingState(peer, command.Request, history.Result);
            else if (command != history.Command) SendCraftingState(peer, command.Request, "Request identity was already used.");
            return;
        }
        if (!history.Completed && history.HighWater != 0)
        { SendCraftingState(peer, command.Request, "Another crafting request is pending."); return; }
        history.HighWater = command.Request; history.Command = command; history.Completed = false;
        history.OpenGeneration = _craftingSessions.TryGetValue(peer, out var session) && session.Token == command.Token
            ? session.OpenGeneration : 0;
        if (!GameplaySimulation.QueueEconomyTransaction(() => ExecuteCrafting(peer, command, history)))
            CompleteCrafting(peer, command, history, "Transaction queue is full.");
    }

    private void ExecuteCrafting(int peer, CraftingCommand command, CraftingHistory history)
    {
        if (!_craftingHistories.TryGetValue(peer, out var current) || !ReferenceEquals(current, history)) return;
        if (!_craftingSessions.TryGetValue(peer, out var session) || session.Token != command.Token ||
            session.Entity != command.Ship || session.Generation != command.Generation || session.Station != command.Station ||
            !TradingAccess(peer, command.Ship, command.Generation, command.Station, out var owner) ||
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
            CraftingAction.CancelPending => "Unstarted production canceled.",
            _ => "Items collected."
        });
        CraftingResult result;
        if (command.Action == CraftingAction.Enqueue)
        {
            var recipes = GameplayDefinitions.Current.CraftingRecipes.All;
            if (command.Recipe < 0 || command.Recipe >= recipes.Count)
            { CompleteCrafting(peer, command, history, "Unknown recipe."); return; }
            var recipe = recipes[command.Recipe];
            var allowed = false;
            foreach (var id in station.Definition.CraftingRecipeIds)
                if (id == recipe.Id) { allowed = true; break; }
            if (!allowed) { CompleteCrafting(peer, command, history, "Recipe is unavailable at this station."); return; }
            result = GameWorld.Crafting.Enqueue(queue, cargo, recipe, command.Quantity,
                Math.Max(0, GameplaySimulation.TransactionTick), Committed);
        }
        else if (command.Action == CraftingAction.CancelPending)
            result = GameWorld.Crafting.CancelPending(queue, cargo, Committed);
        else result = GameWorld.Crafting.Pickup(queue, cargo, ItemEntityId.FromNetwork(command.SourceItem),
            command.Quantity, command.DestinationSlot, Committed);
        if (result != CraftingResult.Success) CompleteCrafting(peer, command, history, result.ToString());
    }

    private void CompleteCrafting(int peer, CraftingCommand command, CraftingHistory history, string feedback)
    {
        if (!_craftingHistories.TryGetValue(peer, out var current) || !ReferenceEquals(current, history)) return;
        history.Completed = true;
        history.Result = feedback;
        SendCraftingState(peer, command.Request, feedback);
    }

    private void SendCraftingState(int peer, long request, string feedback)
    {
        if (!GameWorld.Players.TryGetValue(peer, out var owner) || owner.Account is not { } account ||
            owner.ControlledShip is not { } ship || SynchronizationCoordinator == null) return;
        _craftingSessions.TryGetValue(peer, out var session);
        CraftingQueueState? queue = null;
        if (session != null && TradingAccess(peer, session.Entity, session.Generation, session.Station, out _) &&
            ship.Docking.Revision == session.DockingRevision)
            GameWorld.Crafting.TryGet(session.Station, account.RuntimeId, out queue);
        else { _craftingSessions.Remove(peer); session = null; }
        var openGeneration = session?.OpenGeneration ??
            (request != 0 && _craftingHistories.TryGetValue(peer, out var history) && history.Command.Request == request
                ? history.OpenGeneration : _craftingOpenGenerations.GetValueOrDefault(peer));
        using var items = TradeStateCodec.EncodeItems(owner, GetWeaponEntityIndex(ship.EntityId));
        using var state = CraftingStateCodec.Encode(queue, session?.Token ?? 0,
            Math.Max(0, Math.Max(SynchronizationCoordinator.CompletedTick, GameplaySimulation.TransactionTick)), account, items, openGeneration);
        if (CraftingStateSender is { } send)
        {
            if (send(peer, request, feedback, state) != Error.Ok) return;
        }
        else if (peer == 1) ApplyCraftingState(request, feedback, state, true);
        else
        {
            if (RpcId(peer, nameof(ReceiveCraftingState), SynchronizationCoordinator.SessionWireIdentity, request, feedback, state) != Error.Ok) return;
            _publishedItemRevisions[peer] = (owner.ControlGeneration, ship.InventorySyncRevision, ship.EquipmentSyncRevision);
        }
        if (session != null)
        {
            session.PublishedRevision = queue?.Revision ?? -1;
            session.PublishedWalletRevision = account.Revision;
            session.PublishedInventoryRevision = ship.InventorySyncRevision;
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
            if (!TradeStateCodec.DecodeItemReferences(items) || ResolveNetworkEntity(items[2].AsInt32()) != ship.EntityId) return;
            items[2] = ship.EntityId;
            if (!ItemSnapshotCodec.Apply(items, owner, Install)) return;
        }
        var completesPending = request != 0 && request == _pendingCrafting;
        if (completesPending) _pendingCrafting = 0;
        if (currentOpen && !CraftingPending || completesPending) CraftingFeedback = feedback;
        NotifyCraftingChanged();
    }

    private void PublishCrafting()
    {
        Span<int> recipients = stackalloc int[64];
        var count = 0;
        foreach (var (peer, session) in _craftingSessions)
        {
            if (!TradingAccess(peer, session.Entity, session.Generation, session.Station, out var owner) ||
                owner.ControlledShip!.Docking.Revision != session.DockingRevision ||
                !GameWorld.Crafting.TryGet(session.Station, owner.Account!.RuntimeId, out var queue) ||
                queue.Revision != session.PublishedRevision || owner.Account.Revision != session.PublishedWalletRevision ||
                owner.ControlledShip.InventorySyncRevision != session.PublishedInventoryRevision)
                recipients[count++] = peer;
        }
        for (var index = 0; index < count; index++) SendCraftingState(recipients[index], 0, "");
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
        _craftingSessions.Clear(); _craftingHistories.Clear(); _craftingOpenGenerations.Clear();
        CurrentCrafting = null; _pendingCrafting = 0; _craftingOpenStation = 0; _craftingOpenGeneration = 0; CraftingChanged = null;
    }

    private sealed class CraftingSession(int entity, long generation, long station, long token, long dockingRevision, long openGeneration)
    {
        internal readonly int Entity = entity;
        internal readonly long Generation = generation, Station = station, Token = token, DockingRevision = dockingRevision;
        internal readonly long OpenGeneration = openGeneration;
        internal long PublishedRevision = -1, PublishedWalletRevision = -1, PublishedInventoryRevision = -1;
    }

    private sealed class CraftingHistory
    {
        internal long HighWater;
        internal long OpenGeneration;
        internal CraftingCommand Command;
        internal bool Completed;
        internal string Result = "";
    }
}
