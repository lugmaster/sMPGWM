using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private const int DescriptorRowsPerBatch = 64;
    private const int MaxFieldDescriptors = AsteroidBaselineProtocol.MaxFields;
    private readonly Dictionary<int, int> _sentDiscoveryRevision = new();
    private readonly List<AsteroidFieldRecord> _pendingFieldDescriptors = new();
    private int _expectedFieldDescriptors = -1;

    private bool SendAsteroidDiscovery(int peer, bool descriptors)
    {
        if (descriptors)
        {
            var fields = GameWorld.AsteroidFieldDescriptors;
            for (var offset = 0; offset < Math.Max(1, fields.Count); offset += DescriptorRowsPerBatch)
            {
                using var rows = new Array();
                for (var i = offset; i < Math.Min(offset + DescriptorRowsPerBatch, fields.Count); i++)
                {
                    var field = fields[i];
                    using var row = new Array { field.FieldId, field.PresetIndex, field.Center.X, field.Center.Y, field.Radius, field.InstanceCount, field.SystemId };
                    rows.Add(row);
                }
                if (RpcId(peer, nameof(ReceiveAsteroidDescriptors), SynchronizationCoordinator!.SessionWireIdentity, fields.Count, offset, rows) != Error.Ok)
                { RejectJoin(peer, "Field descriptor send failed."); return false; }
            }
        }
        using var discoveries = new Array();
        foreach (var id in GameWorld.CaptureAsteroidDiscoveries(peer)) discoveries.Add(id);
        if (RpcId(peer, nameof(ReceiveAsteroidDiscoveries), SynchronizationCoordinator!.SessionWireIdentity, discoveries) != Error.Ok)
        { RejectJoin(peer, "Field discovery send failed."); return false; }
        _sentDiscoveryRevision[peer] = GameWorld.AsteroidDiscoveryRevision(peer);
        return true;
    }

    private void PublishAsteroidDiscovery()
    {
        foreach (var player in GameWorld.Participants)
        {
            var peer = player.ControllingPeerId;
            if (peer == 1 || !CanSendToPeer(peer) || !_sentDiscoveryRevision.TryGetValue(peer, out var previous) ||
                previous == GameWorld.AsteroidDiscoveryRevision(peer)) continue;
            SendAsteroidDiscovery(peer, false);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveAsteroidDescriptors(string session, int total, int offset, Array rows)
    {
        if (!IsHostMessage() || SynchronizationCoordinator?.SessionWireIdentity != session) return;
        if (total < 0 || total > MaxFieldDescriptors || offset < 0 || rows.Count > DescriptorRowsPerBatch ||
            offset + rows.Count > total || (rows.Count == 0 && total != 0))
        { FailSession("Invalid field descriptors."); return; }
        if (offset == 0) { _pendingFieldDescriptors.Clear(); _expectedFieldDescriptors = total; }
        if (_expectedFieldDescriptors != total || _pendingFieldDescriptors.Count != offset)
        { FailSession("Incomplete field descriptors."); return; }
        foreach (var value in rows)
        {
            if (value.VariantType != Variant.Type.Array) { FailSession("Invalid field descriptor row."); return; }
            using var row = value.AsGodotArray();
            if (row.Count != 7 || row[0].VariantType != Variant.Type.Int || row[1].VariantType != Variant.Type.Int ||
                row[5].VariantType != Variant.Type.Int || row[6].VariantType != Variant.Type.Int ||
                !Number(row[2]) || !Number(row[3]) || !Number(row[4]))
            { FailSession("Invalid field descriptor values."); return; }
            var id = row[0].AsInt64(); var preset = row[1].AsInt64(); var count = row[5].AsInt64(); var system = row[6].AsInt64();
            var radius = row[4].AsDouble();
            var center = new Vector2((float)row[2].AsDouble(), (float)row[3].AsDouble());
            if (id <= 0 || id > int.MaxValue || preset < 0 || preset >= (AsteroidPreparation.Current?.Definitions.Fields.Count ?? 0) || count <= 0 || count > AsteroidBaselineProtocol.MaxInstances ||
                system < -1 || system > int.MaxValue || !center.IsFinite() || !double.IsFinite(radius) || radius <= 0 || radius > 1000000)
            { FailSession("Invalid field descriptor bounds."); return; }
            _pendingFieldDescriptors.Add(new((int)id, (int)preset, center, (int)count) { Radius = (float)radius, SystemId = (int)system });
        }
        if (_pendingFieldDescriptors.Count != total) return;
        try { GameWorld.SetAsteroidFieldDescriptors(_pendingFieldDescriptors); }
        catch (ArgumentException) { FailSession("Invalid field descriptor geometry."); }
        _pendingFieldDescriptors.Clear();
        _expectedFieldDescriptors = -1;
    }

    private static bool Number(Variant value) => value.VariantType is Variant.Type.Float or Variant.Type.Int;

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveAsteroidDiscoveries(string session, Array rows)
    {
        if (!IsHostMessage() || SynchronizationCoordinator?.SessionWireIdentity != session) return;
        if (rows.Count > MaxFieldDescriptors) { FailSession("Oversized field discoveries."); return; }
        var ids = new int[rows.Count];
        for (var i = 0; i < ids.Length; i++)
        {
            if (rows[i].VariantType != Variant.Type.Int || rows[i].AsInt64() <= 0 || rows[i].AsInt64() > int.MaxValue)
            { FailSession("Invalid field discovery."); return; }
            ids[i] = rows[i].AsInt32();
        }
        if (!GameWorld.ApplyAsteroidDiscoveries(ids)) FailSession("Unknown discovered field.");
    }
}
