using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    public Action<AsteroidBaseline>? InstallAsteroids { get; set; }
    public IReadOnlyList<AsteroidFieldRecord> AsteroidFields { get; set; } = Array.Empty<AsteroidFieldRecord>();
    public IReadOnlyList<AsteroidInstanceRecord> AsteroidInstances { get; set; } = Array.Empty<AsteroidInstanceRecord>();
    public bool AsteroidBaselineReady => IsHost() || _hasAsteroidBaseline;

    private const long StaticAsteroidBaselineId = 1;
    private readonly Dictionary<int, long> _sentAsteroidBaselines = new();
    private readonly HashSet<int> _asteroidReadyPeers = new();
    private AsteroidBaselineCollector? _asteroidCollector;
    private AsteroidBaseline? _pendingAsteroidInstall;
    private long _latestAsteroidBaseline;
    private bool _asteroidInstallQueued;
    private bool _hasAsteroidBaseline;
    private bool _spawnReadySent;

    private bool SendAsteroidBaseline(int peer)
    {
        var baseline = new AsteroidBaseline(SynchronizationCoordinator!.Session, StaticAsteroidBaselineId,
            AsteroidFields, AsteroidInstances);
        _sentAsteroidBaselines[peer] = baseline.BaselineId;
        _asteroidReadyPeers.Remove(peer);
        using var begin = AsteroidBaselineCodec.EncodeBegin(baseline);
        if (RpcId(peer, nameof(ReceiveAsteroidBegin), begin) != Error.Ok)
        {
            RejectJoin(peer, "Asteroid baseline begin send failed.");
            return false;
        }
        var chunks = AsteroidBaselineProtocol.ChunkCount(baseline.Instances.Count);
        for (var i = 0; i < chunks; i++)
        {
            using var chunk = AsteroidBaselineCodec.EncodeChunk(baseline, i);
            if (RpcId(peer, nameof(ReceiveAsteroidChunk), chunk) == Error.Ok) continue;
            RejectJoin(peer, "Asteroid baseline chunk send failed.");
            return false;
        }
        return SendWorldResourceBaseline(peer);
    }

    private bool CanReceiveAsteroidBaseline() => IsHostMessage() && SynchronizationCoordinator != null &&
        _clientJoin.Phase is ClientJoinPhase.AwaitingItems or ClientJoinPhase.AwaitingCompletion &&
        !_clientJoin.Expired(Time.GetTicksMsec());

    private bool IsStaleAsteroidEnvelope(Godot.Collections.Array payload, int sessionIndex, int baselineIndex)
    {
        if (payload.Count <= Math.Max(sessionIndex, baselineIndex)) return false;
        if (payload[sessionIndex].VariantType == Variant.Type.String &&
            payload[sessionIndex].AsString() != SynchronizationCoordinator!.SessionWireIdentity) return true;
        return payload[baselineIndex].VariantType == Variant.Type.Int &&
            payload[baselineIndex].AsInt64() < _latestAsteroidBaseline;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveAsteroidBegin(Godot.Collections.Array payload)
    {
        if (!CanReceiveAsteroidBaseline() || IsStaleAsteroidEnvelope(payload,
                AsteroidBaselineProtocol.Begin.Session, AsteroidBaselineProtocol.Begin.Baseline)) return;
        if (!AsteroidBaselineCodec.TryReadBegin(payload, out var session, out var baseline, out var total,
                out var chunks, out var fields) || AsteroidPreparation.Current is not { } assets)
        {
            FailSession("Invalid asteroid baseline begin or missing prepared assets.");
            return;
        }
        _asteroidCollector ??= new AsteroidBaselineCollector(SynchronizationCoordinator!.Session, assets.Definitions);
        var result = _asteroidCollector.Begin(1, AsteroidBaselineProtocol.Version, session, baseline, total, chunks, fields);
        if (result == AsteroidBaselineAdmission.Rejected) { FailSession(_asteroidCollector.Error); return; }
        if (result == AsteroidBaselineAdmission.Ignored) return;
        if (baseline > _latestAsteroidBaseline)
        {
            _latestAsteroidBaseline = baseline;
            _hasAsteroidBaseline = false;
            _pendingAsteroidInstall = null;
        }
        if (result == AsteroidBaselineAdmission.Complete) QueueAsteroidInstallation();
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveAsteroidChunk(Godot.Collections.Array payload)
    {
        if (!CanReceiveAsteroidBaseline() || IsStaleAsteroidEnvelope(payload,
                AsteroidBaselineProtocol.Chunk.Session, AsteroidBaselineProtocol.Chunk.Baseline)) return;
        if (!AsteroidBaselineCodec.TryReadChunk(payload, out var session, out var baseline, out var index, out var instances))
        {
            FailSession("Invalid asteroid baseline chunk.");
            return;
        }
        if (_asteroidCollector == null || baseline != _latestAsteroidBaseline) return;
        var result = _asteroidCollector.Chunk(1, session, baseline, index, instances);
        if (result == AsteroidBaselineAdmission.Rejected) { FailSession(_asteroidCollector.Error); return; }
        if (result == AsteroidBaselineAdmission.Complete) QueueAsteroidInstallation();
    }

    private void QueueAsteroidInstallation()
    {
        if (_hasAsteroidBaseline || !_hasResourceBaseline || _asteroidCollector?.Completed is not { } baseline) return;
        _pendingAsteroidInstall = baseline;
        if (_asteroidInstallQueued) return;
        _asteroidInstallQueued = true;
        CallDeferred(nameof(InstallPendingAsteroidBaseline));
    }

    private async void InstallPendingAsteroidBaseline()
    {
        var baseline = _pendingAsteroidInstall;
        if (_stopped || !IsInsideTree() || baseline == null) { _asteroidInstallQueued = false; return; }
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _asteroidInstallQueued = false;
        if (_stopped || !IsInsideTree() || SynchronizationCoordinator?.Session != baseline.Session) return;
        if (!ReferenceEquals(baseline, _pendingAsteroidInstall)) { QueueAsteroidInstallation(); return; }
        if (_clientJoin.Expired(Time.GetTicksMsec())) { FailSession("Asteroid baseline installation timed out."); return; }
        try
        {
            if (InstallAsteroids == null) throw new InvalidOperationException("Asteroid installation has not been configured.");
            InstallAsteroids(baseline);
            if (_stopped || !ReferenceEquals(baseline, _pendingAsteroidInstall)) return;
            _pendingAsteroidInstall = null;
            _hasAsteroidBaseline = true;
            AsteroidFields = baseline.Fields;
            AsteroidInstances = baseline.Instances;
            using var ready = AsteroidBaselineCodec.EncodeReady(baseline.Session, baseline.BaselineId);
            if (RpcId(1, nameof(ReceiveAsteroidReady), ready) != Error.Ok)
            { FailSession("Asteroid readiness acknowledgement failed."); return; }
            TryConfirmSpawnReady();
        }
        catch (Exception error) { FailSession($"Asteroid baseline installation failed: {error.Message}"); }
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveAsteroidReady(Godot.Collections.Array payload)
    {
        var peer = Multiplayer.GetRemoteSenderId();
        if (!IsHost() || !_joins.Is(peer, PeerJoinPhase.Spawning) ||
            !_sentAsteroidBaselines.TryGetValue(peer, out var expected) ||
            !AsteroidBaselineCodec.TryReadReady(payload, out var session, out var baseline) ||
            session != SynchronizationCoordinator!.Session || baseline != expected || _joins.Expired(peer, Time.GetTicksMsec())) return;
        _asteroidReadyPeers.Add(peer);
    }

    private void TryConfirmSpawnReady()
    {
        if (_stopped || _spawnReadySent || !_hasAsteroidBaseline || !_hasResourceBaseline || !_hasDockingBaseline || !_hasItemBaseline || !_hasWeaponMap || !_hasWalletBaseline ||
            _clientJoin.Phase != ClientJoinPhase.AwaitingCompletion || _clientJoin.Expired(Time.GetTicksMsec()) ||
            GameWorld.LocalParticipant is not { } owner) return;
        _spawnReadySent = true;
        if (RpcId(1, nameof(ConfirmSpawnReady), SynchronizationCoordinator!.SessionWireIdentity,
                owner.ControlledShip is { } controlled ? GetWeaponEntityIndex(controlled.EntityId) : 0,
                owner.ControlGeneration) != Error.Ok) FailSession("Spawn acknowledgement failed.");
    }

    private void RemovePeerAsteroids(int peer)
    {
        _sentAsteroidBaselines.Remove(peer);
        _asteroidReadyPeers.Remove(peer);
    }

    private void ClearAsteroids()
    {
        ClearWorldResources();
        _asteroidCollector?.Reset();
        _asteroidCollector = null;
        _pendingAsteroidInstall = null;
        _latestAsteroidBaseline = 0;
        _asteroidInstallQueued = _hasAsteroidBaseline = _spawnReadySent = false;
        _sentAsteroidBaselines.Clear();
        _asteroidReadyPeers.Clear();
        InstallAsteroids = null;
        AsteroidFields = Array.Empty<AsteroidFieldRecord>();
        AsteroidInstances = Array.Empty<AsteroidInstanceRecord>();
    }
}
