using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private readonly Dictionary<int, (long Request, TransferResult Result)> _groupOutcomes = new();
    public bool WeaponGroupRequestPending => _pendingItemRequest != 0;
    public event Action? WeaponGroupRequestFinished;
    private readonly Dictionary<int, long> _itemRequests = new();
    private readonly Dictionary<int, ulong> _itemRequestTimes = new();
    private readonly Dictionary<int, (long Generation, long Inventory, long Equipment)> _publishedItemRevisions = new();
    private readonly Dictionary<(int Recipient, int Owner), (long Generation, long Revision)> _groupPublished = new();
    private long _nextItemRequest;
    private long _pendingItemRequest;
    private bool _hasItemBaseline;
    public bool ItemBaselineReady => IsHost() || _hasItemBaseline;
    public event Action? ItemBindingChanged;
    public event Action<string>? ItemFeedback;

    internal void ResetItemBinding()
    {
        _hasItemBaseline = false;
        _pendingItemRequest = 0;
        UpgradePending = false;
        ItemBindingChanged?.Invoke();
    }

    public TransferResult RequestItemTransfer(TransferRequest request)
    {
        if (_stopped || SynchronizationCoordinator == null || GameWorld.LocalParticipant is not { } player ||
            (IsHost() ? !MovementReady(player.ControllingPeerId) : _clientJoin.Phase != ClientJoinPhase.Ready || !_hasItemBaseline))
            return TransferResult.InvalidSession;
        if (IsHost())
        {
            return GameplaySimulation.QueueTransfer(player.ControllingPeerId, player.ControlledShip?.EntityId ?? "",
                player.ControlGeneration, request, result =>
                {
                    if (result is not (TransferResult.Success or TransferResult.NoChange))
                        ItemFeedback?.Invoke("Item transfer rejected: " + result);
                }) ? TransferResult.Pending : TransferResult.PublicationInProgress;
        }
        if (_pendingItemRequest != 0) return TransferResult.Pending;
        var entityIndex = player.ControlledShip is { } controlled ? GetNetworkEntityIndex(controlled.EntityId) : 0;
        if (player.ControlledShip != null && entityIndex == 0) return TransferResult.InvalidSession;
        _pendingItemRequest = ++_nextItemRequest;
        var result = RpcId(1, nameof(TransferItems), SynchronizationCoordinator.SessionWireIdentity, _pendingItemRequest,
            entityIndex, player.ControlGeneration,
            request.Source.InventoryAddress ?? -1, EquipmentIndex(request.Source), checked((long)request.SourceEntity.Value),
            request.Destination.InventoryAddress ?? -1, EquipmentIndex(request.Destination),
            request.DestinationEntity is { } target ? checked((long)target.Value) : 0L,
            request.InventoryRevision, request.EquipmentRevision, request.Quantity ?? 0, request.RuntimeSlot ?? -1);
        if (result == Error.Ok) return TransferResult.Pending;
        _pendingItemRequest = 0;
        return TransferResult.InvalidSession;
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TransferItems(string session, long request, int entity, long generation, int sourceIndex, int sourceSlot, long sourceId,
        int targetIndex, int targetSlot, long targetId, long inventoryRevision, long equipmentRevision, int quantity, int runtimeSlot)
    {
        var peer = Multiplayer.GetRemoteSenderId();
        if (!IsHost() || !MovementReady(peer) || SynchronizationCoordinator == null || session != SynchronizationCoordinator.SessionWireIdentity ||
            request <= 0 || generation < 0 || entity < 0 || !GameWorld.Players.TryGetValue(peer, out var owner)) return;
        var entityName = entity == 0 ? "" : ResolveNetworkEntity(entity);
        if (entityName == null || (owner.ControlledShip?.EntityId ?? "") != entityName || owner.ControlGeneration != generation) return;
        if (!AllowRequest(_itemRequestTimes, peer, 30))
        {
            ReplyItemTransfer(peer, request, TransferResult.PublicationInProgress, entity, generation);
            return;
        }
        var result = TransferResult.StaleRevision;
        if (!_itemRequests.TryGetValue(peer, out var previous) || request > previous)
        {
            _itemRequests[peer] = request;
            if (sourceId <= 0 || targetId < 0 || quantity < 0 || runtimeSlot is < -1 or >= RuntimeSlotDefinition.Maximum || !ValidCell(sourceIndex, sourceSlot) || !ValidCell(targetIndex, targetSlot))
                result = TransferResult.InvalidLocation;
            else
            {
                var transfer = new TransferRequest(0, Cell(sourceIndex, sourceSlot), ItemEntityId.FromNetwork(sourceId),
                    Cell(targetIndex, targetSlot), targetId == 0 ? null : ItemEntityId.FromNetwork(targetId), inventoryRevision, equipmentRevision, quantity == 0 ? null : quantity, runtimeSlot == -1 ? null : runtimeSlot);
                if (GameplaySimulation.QueueTransfer(peer, entityName, generation, transfer,
                    outcome => ReplyItemTransfer(peer, request, outcome, entity, generation))) return;
                result = TransferResult.PublicationInProgress;
            }
        }
        ReplyItemTransfer(peer, request, result, entity, generation);
    }

    internal TransferResult RequestConsumable(string definitionId, bool equipped, long revision)
    {
        if (_stopped || SynchronizationCoordinator == null || !ItemBaselineReady ||
            GameWorld.LocalParticipant is not { ControlledShip: { } ship } owner) return TransferResult.InvalidSession;
        var index = GameplayDataSystem.GameplayDefinitions.Current.Items.GetIndexById(definitionId);
        if (IsHost()) return SetConsumable(ship, index, equipped, revision);
        if (_pendingItemRequest != 0) return TransferResult.Pending;
        _pendingItemRequest = ++_nextItemRequest;
        if (RpcId(1, nameof(ChangeConsumable), SynchronizationCoordinator.SessionWireIdentity, _pendingItemRequest,
                owner.ControlGeneration, index, equipped, revision) == Error.Ok) return TransferResult.Pending;
        _pendingItemRequest = 0;
        return TransferResult.InvalidSession;
    }

    private static TransferResult SetConsumable(ShipSystem.ShipController ship, int index, bool equipped, long revision)
    {
        var items = GameplayDataSystem.GameplayDefinitions.Current.Items.All;
        if (index < 0 || index >= items.Count || items[index] is not ConsumableItemDefinition item)
            return TransferResult.IncompatiblePlacement;
        if (equipped)
        {
            var slots = ship.InventoryController.InventorySnapshot.Slots;
            var found = false;
            for (var i = 0; i < slots.Count; i++)
                if (slots[i]?.DefinitionId == item.Id) { found = true; break; }
            if (!found) return TransferResult.StaleEntity;
        }
        return ship.EquipmentController.SetConsumable(item.Id, equipped, revision);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ChangeConsumable(string session, long request, long generation, int index, bool equipped, long revision)
    {
        var peer = Multiplayer.GetRemoteSenderId();
        if (!IsHost() || !MovementReady(peer) || SynchronizationCoordinator == null ||
            session != SynchronizationCoordinator.SessionWireIdentity || request <= 0 ||
            !GameWorld.Players.TryGetValue(peer, out var owner) || owner.ControlledShip is not { } ship) return;
        var result = TransferResult.StaleRevision;
        if (generation == owner.ControlGeneration && AllowRequest(_itemRequestTimes, peer, 30) &&
            (!_itemRequests.TryGetValue(peer, out var previous) || request > previous))
        {
            _itemRequests[peer] = request;
            result = SetConsumable(ship, index, equipped, revision);
        }
        ReplyItemTransfer(peer, request, result, GetNetworkEntityIndex(ship.EntityId), owner.ControlGeneration);
    }

    public TransferResult RequestWeaponGroups(int slot, long identity, long revision, bool primary, bool secondary)
    {
        if (_stopped || !ItemBaselineReady || GameWorld.LocalParticipant is not { } player || player.ControlledShip is not { } ship)
            return TransferResult.InvalidSession;
        if (IsHost()) return ship.RequestWeaponGroups(slot, ItemEntityId.FromNetwork(identity), revision, primary, secondary);
        if (_pendingItemRequest != 0) return TransferResult.Pending;
        _pendingItemRequest = ++_nextItemRequest;
        if (RpcId(1, nameof(ChangeWeaponGroups), SynchronizationCoordinator!.SessionWireIdentity, _pendingItemRequest,
                player.ControlGeneration, slot, identity, revision, primary, secondary) == Error.Ok) return TransferResult.Pending;
        _pendingItemRequest = 0;
        return TransferResult.InvalidSession;
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ChangeWeaponGroups(string session, long request, long generation, int slot, long identity, long revision, bool primary, bool secondary)
    {
        var peer = Multiplayer.GetRemoteSenderId();
        if (!IsHost() || !MovementReady(peer) || SynchronizationCoordinator == null || session != SynchronizationCoordinator.SessionWireIdentity ||
            !GameWorld.Players.TryGetValue(peer, out var player) || player.ControlledShip is not { } ship || request <= 0) return;
        if (_groupOutcomes.TryGetValue(peer, out var cached) && cached.Request == request)
        {
            ReplyItemTransfer(peer, request, cached.Result, GetNetworkEntityIndex(ship.EntityId), player.ControlGeneration);
            return;
        }
        var result = TransferResult.StaleRevision;
        if (AllowRequest(_itemRequestTimes, peer, 30) && (!_itemRequests.TryGetValue(peer, out var previous) || request > previous))
        {
            _itemRequests[peer] = request;
            if (generation == player.ControlGeneration && identity > 0)
                result = ship.RequestWeaponGroups(slot, ItemEntityId.FromNetwork(identity), revision, primary, secondary);
        }
        _groupOutcomes[peer] = (request, result);
        ReplyItemTransfer(peer, request, result, GetNetworkEntityIndex(ship.EntityId), player.ControlGeneration);
    }

    private static int EquipmentIndex(ItemCellAddress cell)
    {
        if (cell.EquipmentSlotKey == null) return -1;
        var slots = EquipmentSlotDefinition.Defaults;
        for (var index = 0; index < slots.Count; index++)
            if (slots[index].Key == cell.EquipmentSlotKey) return index;
        return -2;
    }

    private static bool ValidCell(int index, int slot) =>
        index >= 0 && index < ItemSnapshotCodec.MaxInventorySlots && slot == -1 ||
        index == -1 && (uint)slot < EquipmentSlotDefinition.Defaults.Count;
    private static ItemCellAddress Cell(int index, int slot) => index >= 0 ? ItemCellAddress.Inventory(index) :
        ItemCellAddress.Equipment(EquipmentSlotDefinition.Defaults[slot].Key);

    private bool SendItems(int peer)
    {
        PublishWorldResources();
        var player = GameWorld.Players[peer];
        PrepareWeaponReplication(player);
        using var payload = ItemSnapshotCodec.Encode(player);
        payload[2] = player.ControlledShip is { } ship ? GetNetworkEntityIndex(ship.EntityId) : 0;
        if (RpcId(peer, nameof(ReceiveItems), SynchronizationCoordinator!.SessionWireIdentity, payload) != Error.Ok)
        {
            FailSession("Inventory snapshot send failed.");
            return false;
        }
        _publishedItemRevisions[peer] = (player.ControlGeneration, player.ControlledShip?.InventorySyncRevision ?? 0, player.ControlledShip?.EquipmentSyncRevision ?? 0);
        return true;
    }

    private bool ItemsNeedPublication(WorldSystem.PlayerSession player) =>
        !_publishedItemRevisions.TryGetValue(player.ControllingPeerId, out var published) ||
        published != (player.ControlGeneration, player.ControlledShip?.InventorySyncRevision ?? 0,
            player.ControlledShip?.EquipmentSyncRevision ?? 0);

    private void PublishItemChanges()
    {
        if (!PublishRemoteEquipment())
        {
            FailSession("Equipment snapshot send failed.");
            return;
        }
        foreach (var player in GameWorld.Participants)
        {
            var peer = player.ControllingPeerId;
            if (_joins.Is(peer, PeerJoinPhase.Ready) && ItemsNeedPublication(player) && !SendItems(peer)) return;
        }
    }

    private bool PublishRemoteEquipment(int? joiningPeer = null)
    {
        var recipients = _joins.Snapshot();
        if (recipients.Length == 0) return true;
        foreach (var participant in GameWorld.Participants)
        {
            if (participant.ControlledShip is not { } ship) continue;
            var owner = participant.ControllingPeerId;
            var version = (participant.ControlGeneration, ship.EquipmentSyncRevision);
            Godot.Collections.Array? slots = null, groups = null;
            Variant slotsValue = default, groupsValue = default;
            try
            {
                foreach (var (recipient, join) in recipients)
                {
                    if (recipient == owner || (joiningPeer.HasValue ? recipient != joiningPeer : join.Phase != PeerJoinPhase.Ready)) continue;
                    var key = (recipient, owner);
                    if (_groupPublished.TryGetValue(key, out var previous) && previous == version) continue;
                    if (slots == null)
                    {
                        var snapshot = ship.EquipmentController.EquipmentSnapshot;
                        slots = ItemSnapshotCodec.EncodeSlots(snapshot.Slots);
                        groups = WeaponGroupSnapshotCodec.Encode(snapshot.WeaponGroupConfiguration, snapshot.EquippedConsumables);
                        slotsValue = slots;
                        groupsValue = groups;
                    }
                    if (RpcId(recipient, nameof(ReceiveRemoteEquipment), (ReadOnlySpan<Variant>)[
                            SynchronizationCoordinator!.SessionWireIdentity, owner, participant.ControlGeneration,
                            ship.EquipmentSyncRevision, slotsValue, groupsValue]) != Error.Ok) return false;
                    _groupPublished[key] = version;
                }
            }
            finally
            {
                slotsValue.Dispose(); groupsValue.Dispose();
                slots?.Dispose(); groups?.Dispose();
            }
        }

        return true;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveRemoteEquipment(string session, int owner, long generation, long revision, Godot.Collections.Array rows,
        Godot.Collections.Array groupRows)
    {
        if (!IsHostMessage() || SynchronizationCoordinator == null || session != SynchronizationCoordinator.SessionWireIdentity || !_clientJoin.HasWorld ||
            !GameWorld.Players.TryGetValue(owner, out var player) || generation != player.ControlGeneration || player.ControlledShip is not { } ship ||
            rows.Count != ship.EquipmentSyncSlotCount || revision < ship.EquipmentSyncRevision || revision == long.MaxValue) return;
        if (!ItemSnapshotCodec.DecodeSlots(rows, new HashSet<long>(), out var slots) ||
            !WeaponGroupSnapshotCodec.TryDecode(groupRows, out var groups, out var equippedConsumables))
        {
            FailSession("Invalid equipment snapshot.");
            return;
        }
        if (!ship.ApplyEquipmentSyncState(slots, revision, groups, equippedConsumables))
            FailSession("Invalid equipment snapshot.");
    }

    private void ReplyItemTransfer(int peer, long request, TransferResult result, int entity, long generation)
    {
        if (!GameWorld.Players.ContainsKey(peer) || _stopped) return;
        PublishWorldTopology();
        // The reliable owner snapshot precedes the acknowledgement, including stale-request recovery.
        if (SendItems(peer) && RpcId(peer, nameof(ItemTransferResult), SynchronizationCoordinator!.SessionWireIdentity,
                request, (int)result, entity, generation) != Error.Ok) FailSession("Item transfer acknowledgement failed.");
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveItems(string session, Godot.Collections.Array rows)
    {
        if (!IsHostMessage() || SynchronizationCoordinator == null || session != SynchronizationCoordinator.SessionWireIdentity || !_clientJoin.HasWorld) return;
        if (GameWorld.LocalParticipant is not { } owner) return;
        if (ItemSnapshotCodec.IsOldBinding(rows, owner)) return;
        if (rows.Count != 10 || rows[2].VariantType != Variant.Type.Int || rows[2].AsInt64() is < 0 or > int.MaxValue)
        { FailSession("Invalid inventory binding."); return; }
        var index = rows[2].AsInt32();
        var entity = index == 0 ? "" : ResolveNetworkEntity(index);
        if (entity == null) { FailSession("Unknown inventory binding."); return; }
        rows[2] = entity;
        if (!_hasItemBaseline) ReportInitialization("Network: applying initial inventory and equipment");
        if (!ItemSnapshotCodec.Apply(rows, owner))
        {
            FailSession("Invalid inventory snapshot.");
            return;
        }
        PrepareWeaponReplication(owner);
        var wasReady = _hasItemBaseline;
        _hasItemBaseline = true;
        if (!wasReady) ItemBindingChanged?.Invoke();
        if (_stopped || !_clientJoin.ApplyItems(Time.GetTicksMsec())) return;
        TryConfirmSpawnReady();
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ItemTransferResult(string session, long request, int result, int entity, long generation)
    {
        if (!IsHostMessage() || SynchronizationCoordinator == null || session != SynchronizationCoordinator.SessionWireIdentity ||
            !_hasItemBaseline || !Enum.IsDefined((TransferResult)result)) return;
        if (request != _pendingItemRequest || request == 0 || GameWorld.LocalParticipant is not { } player ||
            player.ControlGeneration != generation || entity < 0 ||
            (player.ControlledShip?.EntityId ?? "") != (entity == 0 ? "" : ResolveNetworkEntity(entity))) return;
        FinishItemRequest((TransferResult)result);
    }

    private void FinishItemRequest(TransferResult result)
    {
        _pendingItemRequest = 0;
        if (UpgradePending)
        {
            UpgradePending = false;
            UpgradeFinished?.Invoke(UpgradeFeedback(result));
        }
        else if (result is not (TransferResult.Success or TransferResult.NoChange))
            ItemFeedback?.Invoke("Item transfer rejected: " + result);
        WeaponGroupRequestFinished?.Invoke();
    }

    private void RemovePlayerItems(int peer)
    {
        _publishedWeaponStateTicks.Remove(peer);
        _groupOutcomes.Remove(peer);
        foreach (var key in _groupPublished.Keys)
            if (key.Recipient == peer || key.Owner == peer) _groupPublished.Remove(key);
        _itemRequests.Remove(peer);
        _itemRequestTimes.Remove(peer);
        _publishedItemRevisions.Remove(peer);
    }

    private void ClearItems()
    {
        _groupOutcomes.Clear();
        _groupPublished.Clear();
        _itemRequests.Clear();
        _itemRequestTimes.Clear();
        _publishedItemRevisions.Clear();
        _pendingItemRequest = 0;
        _hasItemBaseline = false;
        UpgradePending = false;
        UpgradeFinished = null;
        WeaponGroupRequestFinished = null;
        ItemFeedback = null;
        ItemBindingChanged = null;
    }
}
