using System;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    public bool UpgradePending { get; private set; }
    public event Action<string>? UpgradeFinished;

    public bool RequestUpgrade(long stationId, ItemEntityId equipment, ItemEntityId[] ingredients, int[] modifierIndices)
    {
        if (_stopped || _pendingItemRequest != 0 || SynchronizationCoordinator == null || !ItemBaselineReady ||
            GameWorld.LocalParticipant is not { ControlledShip: { } ship } owner ||
            !ship.Docking.IsDocked || ship.Docking.StationId != stationId ||
            equipment.Value is 0 or >= long.MaxValue || !ValidUpgradeSize(ingredients.Length, modifierIndices.Length)) return false;
        foreach (var ingredient in ingredients)
            if (ingredient.Value is 0 or >= long.MaxValue) return false;
        var entity = GetNetworkEntityIndex(ship.EntityId);
        if (entity <= 0) return false;
        var request = checked(++_nextItemRequest);
        if (IsHost())
        {
            var command = new UpgradeCommand(request, entity, owner.ControlGeneration, stationId, ship.Docking.Revision,
                ship.InventorySyncRevision, equipment, (ItemEntityId[])ingredients.Clone(), (int[])modifierIndices.Clone());
            if (!GameplaySimulation.QueueEconomyTransaction(new PendingEconomyCommand(this, 1, command))) return false;
        }
        else
        {
            var ids = new long[ingredients.Length];
            for (var index = 0; index < ids.Length; index++) ids[index] = (long)ingredients[index].Value;
            if (RpcId(1, nameof(ReceiveUpgrade), SynchronizationCoordinator.SessionWireIdentity, request, entity,
                    owner.ControlGeneration, stationId, ship.Docking.Revision, ship.InventorySyncRevision,
                    (long)equipment.Value, ids, modifierIndices) != Error.Ok) return false;
        }
        _pendingItemRequest = request;
        UpgradePending = true;
        return true;
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveUpgrade(string session, long request, int entity, long generation, long station,
        long dockingRevision, long inventoryRevision, long equipment, long[] ingredients, int[] modifiers)
    {
        var peer = Multiplayer.GetRemoteSenderId();
        if (!IsHost() || SynchronizationCoordinator?.SessionWireIdentity != session ||
            request is <= 0 or long.MaxValue || entity <= 0 || generation <= 0 || station <= 0 ||
            dockingRevision <= 0 || inventoryRevision < 0 || equipment is <= 0 or long.MaxValue ||
            !GameWorld.Players.TryGetValue(peer, out var owner) || owner.ControlGeneration != generation ||
            owner.ControlledShip is not { } ship || ship.EntityId != ResolveNetworkEntity(entity) ||
            _itemRequests.TryGetValue(peer, out var previous) && previous >= request ||
            !ValidUpgradeSize(ingredients.Length, modifiers.Length)) return;
        _itemRequests[peer] = request;
        if (AllowRequest(_itemRequestTimes, peer, 30))
        {
            var ids = new ItemEntityId[ingredients.Length];
            for (var index = 0; index < ids.Length; index++)
            {
                if (ingredients[index] is <= 0 or long.MaxValue) return;
                ids[index] = ItemEntityId.FromNetwork(ingredients[index]);
            }
            var command = new UpgradeCommand(request, entity, generation, station, dockingRevision, inventoryRevision,
                ItemEntityId.FromNetwork(equipment), ids, modifiers);
            if (GameplaySimulation.QueueEconomyTransaction(new PendingEconomyCommand(this, peer, command))) return;
        }
        ReplyItemTransfer(peer, request, TransferResult.PublicationInProgress, entity, generation);
    }

    private static bool ValidUpgradeSize(int ingredients, int modifiers)
    {
        if (ingredients is <= 0 or >= ItemContainer.MaxCapacity || modifiers < ingredients) return false;
        var data = GameplayDefinitions.Current;
        var maxSlots = 0;
        foreach (var quality in data.ShardQualities.All)
            maxSlots = Math.Max(maxSlots, EquipmentUpgradeRules.ModifierCount(quality));
        foreach (var quality in data.StardustQualities.All)
            maxSlots = Math.Max(maxSlots, EquipmentUpgradeRules.ModifierCount(quality));
        return modifiers <= (long)ingredients * maxSlots;
    }

    internal void ExecuteUpgrade(int peer, UpgradeCommand command)
    {
        var result = TransferResult.InvalidSession;
        if (StationAccess(peer, command.Ship, command.Generation, command.Station, out var owner) &&
            owner.ControlledShip is { } ship && ship.Docking.Revision == command.DockingRevision &&
            GameWorld.TryGetSpaceStation(command.Station, out var station))
        {
            if (ship.InventorySyncRevision != command.InventoryRevision) result = TransferResult.StaleRevision;
            else
            {
                var cargo = ship.InventoryController.ItemContainer;
                try
                {
                    result = GameWorld.ItemStore.TryUpgrade(cargo, command.Equipment, command.Ingredients,
                        command.ModifierIndices, station.Definition)
                        ? TransferResult.Success : TransferResult.IncompatiblePlacement;
                }
                catch (Exception) when (cargo.Revision > command.InventoryRevision)
                {
                    // A publication observer failed after the inventory committed.
                    result = TransferResult.Success;
                }
            }
        }
        if (peer != 1) ReplyItemTransfer(peer, command.Request, result, command.Ship, command.Generation);
        else if (UpgradePending && _pendingItemRequest == command.Request) FinishItemRequest(result);
    }

    private static string UpgradeFeedback(TransferResult result) => result switch
    {
        TransferResult.Success => "",
        TransferResult.InvalidSession => "Upgrade access lost.",
        TransferResult.StaleRevision => "Cargo changed. Review your selection and try again.",
        TransferResult.PublicationInProgress => "Inventory is busy. Please try again.",
        _ => "This upgrade cannot be applied."
    };
}
