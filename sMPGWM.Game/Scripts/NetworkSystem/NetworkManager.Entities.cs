using System;
using System.Collections.Generic;
using Godot;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private readonly SessionEntityRegistry _entityRegistry = new();
    private readonly List<string> _removedEntityNames = new(WorldTopology.MaxEntities);
    private bool _hasEntityMap;

    public int GetNetworkEntityIndex(string entity)
    {
        var index = _entityRegistry.Find(entity);
        if (index != 0 || !IsHost() || !GameWorld.Entities.ContainsKey(entity)) return index;
        return _entityRegistry.GetOrAdd(entity);
    }

    public string? ResolveNetworkEntity(int index) => _entityRegistry.Resolve(index);

    private Godot.Collections.Array NetworkEntityMap()
    {
        // A join can capture state between a despawn and the next topology publication.
        _removedEntityNames.Clear();
        foreach (var entity in _entityRegistry.Names)
            if (!GameWorld.Entities.ContainsKey(entity)) _removedEntityNames.Add(entity);
        foreach (var entity in _removedEntityNames) _entityRegistry.Remove(entity);

        var rows = new Godot.Collections.Array();
        foreach (var entity in GameWorld.Entities.Keys)
        {
            using var row = new Godot.Collections.Array { GetNetworkEntityIndex(entity), entity };
            rows.Add(row);
        }
        return rows;
    }

    private void PublishNetworkEntityMap()
    {
        using var rows = NetworkEntityMap();
        foreach (var (peer, join) in _joins.Snapshot())
            if (join.ReceivesWorld && CanSendToPeer(peer)) RpcId(peer, nameof(ReceiveNetworkEntityMap), SynchronizationCoordinator!.SessionWireIdentity, rows);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveNetworkEntityMap(string session, Godot.Collections.Array rows)
    {
        if (!IsHostMessage() || SynchronizationCoordinator == null || !Guid.TryParseExact(session, "N", out var identity) || identity == Guid.Empty ||
            (_clientJoin.Phase != ClientJoinPhase.AwaitingSnapshot && identity != SynchronizationCoordinator.Session) ||
            rows.Count > WorldTopology.MaxEntities) return;
        var indices = new HashSet<int>(); var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in rows)
        {
            if (value.VariantType != Variant.Type.Array) return;
            using var row = value.AsGodotArray();
            if (row.Count != 2 || row[0].VariantType != Variant.Type.Int || row[1].VariantType != Variant.Type.String ||
                row[0].AsInt64() <= 0 || row[0].AsInt64() > int.MaxValue || !Guid.TryParseExact(row[1].AsString(), "N", out _) ||
                !indices.Add(row[0].AsInt32()) || !names.Add(row[1].AsString())) return;
        }
        _entityRegistry.Clear();
        foreach (var value in rows)
        {
            using var row = value.AsGodotArray();
            var index = row[0].AsInt32(); var name = row[1].AsString();
            _entityRegistry.Register(index, name);
        }
        _shotSession = identity;
        _hasEntityMap = true;
        TryConfirmSpawnReady();
    }

}
