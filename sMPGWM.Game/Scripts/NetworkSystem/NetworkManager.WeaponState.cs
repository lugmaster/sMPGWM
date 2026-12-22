using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private sealed class PublishedWeaponStates
    {
        internal long Generation, EquipmentRevision;
        internal int Ship, Count;
        internal (long Generation, int Target) FirstHit;
        internal readonly ulong[] Ids = new ulong[WeaponSlotPolicy.MaxSlots];
        internal readonly long[] Revisions = new long[WeaponSlotPolicy.MaxSlots];
    }

    private readonly Dictionary<int, PublishedWeaponStates> _publishedWeaponStateTicks = new(MovementSystem.MovementWire.MaxPlayers);
    private readonly Godot.Collections.Array _weaponStatePayload = new();
    private readonly Godot.Collections.Array[] _weaponStateRows = CreateWeaponStateRows();
    private readonly ShipWeaponSyncState[] _capturedWeapons = new ShipWeaponSyncState[WeaponSlotPolicy.MaxSlots];
    private readonly ShipWeaponSyncState[] _decodedWeapons = new ShipWeaponSyncState[WeaponSlotPolicy.MaxSlots];
    internal event Action<ShipController, ShipController>? LocalWeaponHit;

    internal void StageWeaponHit(ShipController shooter, ShipController target)
    {
        if (shooter.ControllingPlayer is not { } player) return;
        if (player == GameWorld.LocalParticipant)
        {
            LocalWeaponHit?.Invoke(shooter, target);
            return;
        }

        // Keep contact order across both physics steps until the owner's reliable weapon update.
        if (!_publishedWeaponStateTicks.TryGetValue(player.ControllingPeerId, out var published) ||
            published.FirstHit.Generation == player.ControlGeneration || !ValidScanPair(shooter, target)) return;
        published.FirstHit = (player.ControlGeneration, GetNetworkEntityIndex(target.EntityId));
    }

    private static Godot.Collections.Array[] CreateWeaponStateRows()
    {
        var rows = new Godot.Collections.Array[WeaponSlotPolicy.MaxSlots];
        for (var i = 0; i < rows.Length; i++)
            rows[i] = new() { 0L, 0L, 0.0, 0L, -1L, 0, -1L, -1L };
        return rows;
    }

    private void PrepareWeaponReplication(PlayerSession player)
    {
        if (player.ControlledShip == null) return;
        if (IsHost() && !_publishedWeaponStateTicks.ContainsKey(player.ControllingPeerId))
            _publishedWeaponStateTicks.Add(player.ControllingPeerId, new());
    }

    private void PublishWeaponStates(long tick)
    {
        foreach (var player in GameWorld.Participants)
        {
            var peer = player.ControllingPeerId;
            if (peer == 1 || !_joins.Is(peer, PeerJoinPhase.Ready) || !CanSendToPeer(peer) || player.ControlledShip is not { } ship) continue;
            var published = _publishedWeaponStateTicks[peer];
            var shipIndex = GetNetworkEntityIndex(ship.EntityId);
            var firstHit = published.FirstHit.Generation == player.ControlGeneration ? published.FirstHit.Target : 0;
            var count = ship.CaptureWeaponSyncState(_capturedWeapons);
            var changed = firstHit != 0 || published.Count != count || published.Ship != shipIndex ||
                published.Generation != player.ControlGeneration || published.EquipmentRevision != ship.EquipmentSyncRevision;
            for (var i = 0; i < count && !changed; i++)
                changed = published.Ids[i] != _capturedWeapons[i].Item || published.Revisions[i] != _capturedWeapons[i].Revision;
            if (!changed) continue;
            _weaponStatePayload.Clear();
            for (var i = 0; i < count; i++)
            {
                var state = _capturedWeapons[i];
                var row = _weaponStateRows[i];
                row[0] = checked((long)state.Item); row[1] = state.Revision; row[2] = state.NextEligibleTick;
                row[3] = state.Sequence; row[4] = state.LastAcceptedTick; row[5] = state.Rounds;
                row[6] = state.ReloadStartTick; row[7] = state.ReloadDeadlineTick;
                _weaponStatePayload.Add(row);
            }
            if (RpcId(peer, MethodName.ReceiveWeaponStates, (ReadOnlySpan<Variant>)[SynchronizationCoordinator!.SessionWireIdentity,
                shipIndex, player.ControlGeneration, ship.EquipmentSyncRevision, tick, firstHit, _weaponStatePayload]) != Error.Ok) continue;
            published.FirstHit = default;
            published.Ship = shipIndex; published.Generation = player.ControlGeneration;
            published.EquipmentRevision = ship.EquipmentSyncRevision; published.Count = count;
            for (var i = 0; i < count; i++)
            {
                published.Ids[i] = _capturedWeapons[i].Item;
                published.Revisions[i] = _capturedWeapons[i].Revision;
            }
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveWeaponStates(string session, int shipIndex, long generation, long revision, long tick, int firstHit,
        Godot.Collections.Array rows)
    {
        if (!IsHostMessage() || SynchronizationCoordinator == null || session != SynchronizationCoordinator.SessionWireIdentity || !ItemBaselineReady ||
            GameWorld.LocalParticipant is not { } player || player.ControlGeneration != generation ||
            player.ControlledShip is not { } ship || ship.EquipmentSyncRevision != revision || rows.Count > WeaponSlotPolicy.MaxSlots ||
            ResolveNetworkEntity(shipIndex) != ship.EntityId ||
            tick < 0 || tick > SnapshotEnvelope.MaxTick || firstHit < 0) return;
        for (var i = 0; i < rows.Count; i++)
        {
            using var value = rows[i];
            if (value.VariantType != Variant.Type.Array) return;
            using var row = value.AsGodotArray();
            if (row.Count != 8) return;
            for (var field = 0; field < 8; field++)
                if (row[field].VariantType != (field == 2 ? Variant.Type.Float : Variant.Type.Int)) return;
            if (row[0].AsInt64() <= 0 || row[5].AsInt64() < 0 || row[5].AsInt64() > int.MaxValue) return;
            _decodedWeapons[i] = new((ulong)row[0].AsInt64(), row[1].AsInt64(), row[2].AsDouble(),
                row[3].AsInt64(), row[4].AsInt64(), row[5].AsInt32(), row[6].AsInt64(), row[7].AsInt64());
        }
        var result = ship.ApplyWeaponSyncState(_decodedWeapons.AsSpan(0, rows.Count), revision, tick);
        if (firstHit > 0 && result is ShipSyncApplyResult.Applied or ShipSyncApplyResult.Stale &&
            ResolveNetworkEntity(firstHit) is { } id && GameWorld.Entities.TryGetValue(id, out var target))
            LocalWeaponHit?.Invoke(ship, target);
    }

    private void ClearWeaponStates()
    {
        LocalWeaponHit = null;
        _publishedWeaponStateTicks.Clear();
        _weaponStatePayload.Dispose();
        foreach (var row in _weaponStateRows) row?.Dispose();
        Array.Clear(_capturedWeapons); Array.Clear(_decodedWeapons);
    }
}
