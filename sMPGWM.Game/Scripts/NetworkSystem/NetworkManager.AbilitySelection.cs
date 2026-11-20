using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AbilitySystem;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private AbilitySelectionEntry[]? _pendingAbilitySelection;
    private string _selectionEntity = "";
    private long _selectionGeneration;

    public void RequestAbilitySelection(IReadOnlyList<AbilitySelectionEntry> entries)
    {
        if (_stopped || GameWorld.LocalPlayer?.PlayerSession is not { ControlledShip: { } ship } owner) return;
        if (IsHost())
        {
            ship.AbilitySelection.Replace(entries);
            return;
        }
        var copy = new AbilitySelectionEntry[entries.Count];
        for (var i = 0; i < copy.Length; i++) copy[i] = entries[i];
        _pendingAbilitySelection = copy;
        _selectionEntity = ship.EntityId;
        _selectionGeneration = owner.ControlGeneration;
        FlushAbilitySelection();
    }

    private bool FlushAbilitySelection()
    {
        if (_pendingAbilitySelection == null) return true;
        if (_stopped || SynchronizationCoordinator == null || GameWorld.LocalPlayer?.PlayerSession is not { ControlledShip: { } ship } owner)
            return false;
        if (ship.EntityId != _selectionEntity || owner.ControlGeneration != _selectionGeneration)
        {
            _pendingAbilitySelection = null;
            return false;
        }
        if (_clientJoin.Phase != ClientJoinPhase.Ready || !ItemBaselineReady) return false;
        var entity = GetWeaponEntityIndex(ship.EntityId);
        if (entity <= 0) return false;
        using var rows = AbilitySelectionCodec.Encode(_pendingAbilitySelection);
        if (RpcId(1, nameof(SelectAbilities), SynchronizationCoordinator.SessionWireIdentity, entity,
                owner.ControlGeneration, rows) != Error.Ok)
        {
            FailSession("Ability selection send failed.");
            return false;
        }
        _pendingAbilitySelection = null;
        return true;
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void SelectAbilities(string session, int entity, long generation, Godot.Collections.Array rows)
    {
        var peer = Multiplayer.GetRemoteSenderId();
        if (!IsHost() || SynchronizationCoordinator == null || session != SynchronizationCoordinator.SessionWireIdentity ||
            !MovementReady(peer) || entity <= 0 || ResolveNetworkEntity(entity) is not { } name ||
            !GameWorld.Players.TryGetValue(peer, out var owner) || owner.ControlGeneration != generation ||
            owner.ControlledShip is not { } ship || ship.EntityId != name ||
            !AbilitySelectionCodec.TryDecode(rows, out var entries)) return;
        try { ship.AbilitySelection.Replace(entries); }
        catch (ArgumentException) { /* Malformed selections leave the authoritative selection unchanged. */ }
    }
}
