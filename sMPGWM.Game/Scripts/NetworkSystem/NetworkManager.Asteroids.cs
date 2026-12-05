using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameConfigSystem;
using FieldBegin = sMPGWM.Scripts.AsteroidSystem.AsteroidFieldProtocol.Begin;
using FieldChunk = sMPGWM.Scripts.AsteroidSystem.AsteroidFieldProtocol.Chunk;
using FieldDelta = sMPGWM.Scripts.AsteroidSystem.AsteroidFieldProtocol.Delta;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    public bool AsteroidBaselineReady => IsHost() || _hasAsteroidBaseline;
    private readonly Dictionary<int, PeerAsteroidInterest> _asteroidPeers = new();
    private readonly Dictionary<int, IncomingAsteroidField> _incomingFields = new();
    private readonly Queue<(int Id, IncomingAsteroidField Field)> _fieldInstallQueue = new();
    private bool _fieldInstallWorker;
    private readonly AsteroidFieldAdmissionHistory _fieldAdmissionHistory = new();
    private readonly HashSet<int> _expectedFields = new();
    private readonly HashSet<int> _asteroidReadyPeers = new();
    private readonly List<int> _fieldRemovals = new();
    private long _nextAsteroidEpoch, _clientInterestEpoch;
    private long _lastAsteroidPublicationTick = -1;
    private bool _hasAsteroidBaseline, _spawnReadySent, _asteroidEventsBound;

    private sealed class PeerAsteroidInterest
    {
        internal readonly Dictionary<int, OutgoingAsteroidField> Fields = new();
        internal readonly List<int> Relevant = new();
        internal long Epoch;
    }

    private sealed class OutgoingAsteroidField
    {
        internal required AsteroidBaseline Baseline;
        internal required AsteroidMiningSnapshot[] Mining;
        internal required long Generation;
        internal required long Deadline;
        internal ulong StartedAt;
        internal int NextChunk;
        internal readonly AsteroidFieldAdmissionProgress Admission = new();
        internal readonly HashSet<long> Dirty = new();
        internal readonly List<long> SentDirty = new();
    }

    private sealed class IncomingAsteroidField
    {
        internal required AsteroidBaselineCollector Collector;
        internal required Vector2 Center;
        internal required long Epoch;
        internal required long Generation;
        internal required long Deadline;
        internal required AsteroidMiningSnapshot[] Mining;
        internal bool Installed, Installing, Synchronized;
        internal readonly CancellationTokenSource Cancellation = new();
        internal readonly AsteroidMiningSnapshot[] Delta = new AsteroidMiningSnapshot[AsteroidBaselineProtocol.RowsPerChunk];
    }

    private bool AreAsteroidFieldsReady(int peer)
    {
        if (!_asteroidPeers.TryGetValue(peer, out var interest) ||
            !GameWorld.Players.TryGetValue(peer, out var owner) || owner.ControlledShip is not { } ship) return false;
        foreach (var field in interest.Fields.Values)
            if (!field.Admission.Ready && GameWorld.IsAsteroidFieldNear(field.Baseline.Fields[0], ship.Position)) return false;
        return true;
    }

    private void BindAsteroidEvents()
    {
        if (_asteroidEventsBound) return;
        GameWorld.AsteroidFieldRegenerated += OnAsteroidFieldRegenerated;
        GameWorld.AsteroidMiningChanged += OnAsteroidMiningChanged;
        _asteroidEventsBound = true;
    }

    private bool SendAsteroidBaseline(int peer)
    {
        BindAsteroidEvents();
        var interest = new PeerAsteroidInterest();
        _asteroidPeers[peer] = interest;
        if (!UpdateAsteroidInterest(peer, interest, true)) return false;
        return SendWorldResourceBaseline(peer);
    }

    private void PublishAsteroidFields()
    {
        if (!IsHost() || SynchronizationCoordinator == null) return;
        var tick = SynchronizationCoordinator.CompletedTick;
        if ((tick & 1) != 0 || tick == _lastAsteroidPublicationTick) return;
        _lastAsteroidPublicationTick = tick;
        BindAsteroidEvents();
        foreach (var pair in _asteroidPeers)
        {
            if (!CanSendToPeer(pair.Key)) continue;
            if (!UpdateAsteroidInterest(pair.Key, pair.Value, false)) return;
            var budget = GameConfig.AsteroidTransferChunksPerTick;
            foreach (var field in pair.Value.Fields.Values)
            {
                if (!field.Admission.Ready && Time.GetTicksMsec() - field.StartedAt > (ulong)NetworkStartupData.ConnectionTimeoutMs)
                { RejectJoin(pair.Key, "Asteroid field admission timed out."); return; }
                var chunks = AsteroidBaselineProtocol.ChunkCount(field.Baseline.Instances.Count);
                while (budget > 0 && field.NextChunk < chunks)
                {
                    var index = field.NextChunk++;
                    using var layout = AsteroidBaselineCodec.EncodeChunk(field.Baseline, index);
                    using var mining = new Godot.Collections.Array();
                    var end = Math.Min(field.Mining.Length, (index + 1) * AsteroidBaselineProtocol.RowsPerChunk);
                    for (var i = index * AsteroidBaselineProtocol.RowsPerChunk; i < end; i++)
                    {
                        using var row = AsteroidMiningCodec.Encode(field.Mining[i]);
                        mining.Add(row);
                    }
                    using var packet = new Godot.Collections.Array { field.Baseline.Fields[0].FieldId,
                        field.Generation, layout, mining };
                    if (RpcId(pair.Key, nameof(ReceiveAsteroidFieldChunk), packet) != Error.Ok)
                    { RejectJoin(pair.Key, "Asteroid field transfer failed."); return; }
                    budget--;
                }
                if (field.Admission.Installed && field.Dirty.Count > 0 && !SendAsteroidFieldChanges(pair.Key, field, ref budget)) return;
                if (GameWorld.IsAsteroidFieldReady(field.Baseline.Fields[0].FieldId) &&
                    field.Admission.TrySendSynchronization(field.Dirty.Count) &&
                    RpcId(pair.Key, nameof(ReceiveAsteroidFieldSynchronized), SynchronizationCoordinator.SessionWireIdentity,
                        field.Baseline.Fields[0].FieldId, field.Generation, field.Baseline.BaselineId) != Error.Ok)
                { RejectJoin(pair.Key, "Asteroid catch-up barrier failed."); return; }
                if (budget == 0) break;
            }
        }
    }

    private bool UpdateAsteroidInterest(int peer, PeerAsteroidInterest interest, bool initial)
    {
        interest.Relevant.Clear();
        if (GameWorld.Players.TryGetValue(peer, out var owner) && owner.ControlledShip is { } ship)
            GameWorld.GetRelevantAsteroidFields(ship.Position, interest.Relevant);
        var changed = initial;
        _fieldRemovals.Clear();
        foreach (var id in interest.Fields.Keys)
            if (!interest.Relevant.Contains(id)) _fieldRemovals.Add(id);
        foreach (var id in _fieldRemovals) { interest.Fields.Remove(id); changed = true; }
        foreach (var id in interest.Relevant)
            if (!interest.Fields.ContainsKey(id))
            {
                if (!BeginAsteroidField(peer, interest, id)) return false;
                changed = true;
            }
        if (!changed) return true;
        interest.Epoch = checked(++_nextAsteroidEpoch);
        _asteroidReadyPeers.Remove(peer);
        using var ids = new Godot.Collections.Array();
        foreach (var id in interest.Relevant) ids.Add(id);
        if (RpcId(peer, nameof(ReceiveAsteroidInterest), SynchronizationCoordinator!.SessionWireIdentity,
                interest.Epoch, ids) == Error.Ok) return true;
        RejectJoin(peer, "Asteroid interest transfer failed.");
        return false;
    }

    private bool BeginAsteroidField(int peer, PeerAsteroidInterest interest, int id)
    {
        var layout = GameWorld.CaptureAsteroidField(id);
        var generation = GameWorld.GetAsteroidFieldGeneration(id);
        var baseline = new AsteroidBaseline(SynchronizationCoordinator!.Session, checked(++_nextAsteroidEpoch),
            layout.Fields, layout.Instances);
        var field = new OutgoingAsteroidField { Baseline = baseline, Mining = GameWorld.CaptureAsteroidMining(id),
            Generation = generation, Deadline = GameWorld.GetAsteroidFieldDeadline(id), StartedAt = Time.GetTicksMsec() };
        interest.Fields[id] = field;
        _asteroidReadyPeers.Remove(peer);
        using var begin = AsteroidBaselineCodec.EncodeBegin(baseline);
        using var packet = new Godot.Collections.Array { id, generation, field.Deadline,
            GameWorld.AsteroidAssets!.Checksum, begin };
        if (RpcId(peer, nameof(ReceiveAsteroidFieldBegin), packet) == Error.Ok) return true;
        RejectJoin(peer, "Asteroid field declaration failed.");
        return false;
    }

    private void OnAsteroidFieldRegenerated(int id)
    {
        foreach (var peer in _asteroidPeers)
            if (peer.Value.Fields.ContainsKey(id) && CanSendToPeer(peer.Key) &&
                !BeginAsteroidField(peer.Key, peer.Value, id)) return;
    }

    private void OnAsteroidMiningChanged(int fieldId, long asteroidId)
    {
        foreach (var peer in _asteroidPeers.Values)
            if (peer.Fields.TryGetValue(fieldId, out var field)) field.Dirty.Add(asteroidId);
    }

    private bool SendAsteroidFieldChanges(int peer, OutgoingAsteroidField field, ref int budget)
    {
        if (budget <= 0) return true;
        using var rows = new Godot.Collections.Array();
        field.SentDirty.Clear();
        foreach (var id in field.Dirty)
        {
            using var row = AsteroidMiningCodec.Encode(GameWorld.AsteroidMiningStates[id].Snapshot);
            rows.Add(row);
            field.SentDirty.Add(id);
            if (rows.Count != AsteroidBaselineProtocol.RowsPerChunk) continue;
            if (!Send()) return false;
            rows.Clear();
            if (--budget == 0) break;
        }
        if (rows.Count > 0)
        {
            if (!Send()) return false;
            budget--;
        }
        foreach (var id in field.SentDirty) field.Dirty.Remove(id);
        field.SentDirty.Clear();
        return true;
        bool Send()
        {
            using var packet = new Godot.Collections.Array { SynchronizationCoordinator!.SessionWireIdentity,
                field.Baseline.Fields[0].FieldId, field.Generation, field.Baseline.BaselineId,
                GameWorld.GetAsteroidFieldDeadline(field.Baseline.Fields[0].FieldId), rows };
            if (RpcId(peer, nameof(ReceiveAsteroidFieldChanges), packet) == Error.Ok) return true;
            RejectJoin(peer, "Asteroid mining update failed.");
            return false;
        }
    }

    private bool IsObsoleteAsteroidSession(Godot.Collections.Array packet, int sessionIndex) =>
        packet.Count > sessionIndex && packet[sessionIndex].VariantType == Variant.Type.String &&
        packet[sessionIndex].AsString() != SynchronizationCoordinator!.SessionWireIdentity;

    private bool CanReceiveAsteroidFields() => IsHostMessage() && SynchronizationCoordinator != null && _clientJoin.HasWorld;

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveAsteroidInterest(string session, long epoch, Godot.Collections.Array ids)
    {
        if (!CanReceiveAsteroidFields() || session != SynchronizationCoordinator!.SessionWireIdentity || epoch <= _clientInterestEpoch) return;
        if (ids.Count > AsteroidBaselineProtocol.MaxFields) { FailSession("Too many relevant asteroid fields."); return; }
        _expectedFields.Clear();
        foreach (var value in ids)
            if (!AsteroidMiningCodec.Integer(value, 1, int.MaxValue, out var id) || !_expectedFields.Add((int)id))
            { FailSession("Invalid asteroid interest set."); return; }
        _clientInterestEpoch = epoch;
        if (_clientJoin.Phase == ClientJoinPhase.AwaitingCompletion) _spawnReadySent = false;
        _fieldRemovals.Clear();
        foreach (var id in _incomingFields.Keys) if (!_expectedFields.Contains(id)) _fieldRemovals.Add(id);
        foreach (var id in _fieldRemovals)
        {
            _incomingFields[id].Cancellation.Cancel();
            _fieldAdmissionHistory.Leave(id, epoch);
            GameWorld.RemoveAsteroidField(id);
            _incomingFields.Remove(id);
        }
        CheckAsteroidInterestReady();
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveAsteroidFieldBegin(Godot.Collections.Array packet)
    {
        if (!CanReceiveAsteroidFields()) return;
        if (packet.Count == FieldBegin.Length && packet[FieldBegin.Layout].VariantType == Variant.Type.Array)
        {
            using var envelope = packet[FieldBegin.Layout].AsGodotArray();
            if (IsObsoleteAsteroidSession(envelope, AsteroidBaselineProtocol.Begin.Session)) return;
        }
        if (packet.Count != FieldBegin.Length || !AsteroidMiningCodec.Integer(packet[FieldBegin.Field], 1, int.MaxValue, out var id) ||
            !AsteroidMiningCodec.Integer(packet[FieldBegin.Generation], 1, long.MaxValue - 1, out var generation) ||
            !AsteroidMiningCodec.Integer(packet[FieldBegin.Deadline], -1, long.MaxValue - 1, out var deadline) ||
            packet[FieldBegin.Content].VariantType != Variant.Type.String || packet[FieldBegin.Layout].VariantType != Variant.Type.Array ||
            AsteroidPreparation.Current is not { } assets || packet[FieldBegin.Content].AsString() != assets.Checksum)
        { FailSession("Invalid asteroid field declaration or content identity."); return; }
        using var begin = packet[FieldBegin.Layout].AsGodotArray();
        if (!AsteroidBaselineCodec.TryReadBegin(begin, out var session, out var epoch, out var total, out var chunks, out var fields) ||
            fields.Length != 1 || fields[0].FieldId != id)
        { FailSession("Invalid asteroid field baseline."); return; }
        if (session != SynchronizationCoordinator!.Session) return;
        if (!AsteroidPopulationValidator.MatchesDescriptor(fields[0], GameWorld.AsteroidFieldDescriptors))
        { FailSession("Asteroid admission differs from its immutable descriptor."); return; }
        if (!_fieldAdmissionHistory.TryBegin((int)id, generation, epoch)) return;
        if (_incomingFields.TryGetValue((int)id, out var old))
        {
            if (epoch <= old.Epoch) return;
            old.Cancellation.Cancel();
        }
        var collector = new AsteroidBaselineCollector(session, assets.Definitions);
        if (collector.Begin(1, AsteroidBaselineProtocol.Version, session, epoch, total, chunks, fields) == AsteroidBaselineAdmission.Rejected)
        { FailSession(collector.Error); return; }
        GameWorld.RemoveAsteroidField((int)id);
        _incomingFields[(int)id] = new IncomingAsteroidField { Collector = collector, Center = fields[0].Center, Epoch = epoch,
            Generation = generation, Deadline = deadline, Mining = new AsteroidMiningSnapshot[total] };
        _hasAsteroidBaseline = false;
        if (_clientJoin.Phase == ClientJoinPhase.AwaitingCompletion) _spawnReadySent = false;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveAsteroidFieldChunk(Godot.Collections.Array packet)
    {
        if (!CanReceiveAsteroidFields()) return;
        if (packet.Count != FieldChunk.Length || !AsteroidMiningCodec.Integer(packet[FieldChunk.Field], 1, int.MaxValue, out var id) ||
            !AsteroidMiningCodec.Integer(packet[FieldChunk.Generation], 1, long.MaxValue - 1, out var generation) ||
            packet[FieldChunk.Layout].VariantType != Variant.Type.Array || packet[FieldChunk.Mining].VariantType != Variant.Type.Array)
        { FailSession("Invalid asteroid field chunk."); return; }
        if (!_incomingFields.TryGetValue((int)id, out var field)) return;
        using var layout = packet[FieldChunk.Layout].AsGodotArray();
        if (IsObsoleteAsteroidSession(layout, AsteroidBaselineProtocol.Chunk.Session)) return;
        if (!AsteroidBaselineCodec.TryReadChunk(layout, field.Center, out var session, out var epoch, out var index, out var instances))
        { FailSession("Invalid asteroid arrangement chunk."); return; }
        if (session != SynchronizationCoordinator!.Session ||
            generation != field.Generation || epoch != field.Epoch || field.Installed || field.Installing) return;
        using var mining = packet[FieldChunk.Mining].AsGodotArray();
        if (mining.Count != instances.Length || index * AsteroidBaselineProtocol.RowsPerChunk + mining.Count > field.Mining.Length)
        { FailSession("Incomplete asteroid mining chunk."); return; }
        for (var i = 0; i < mining.Count; i++)
        {
            if (mining[i].VariantType != Variant.Type.Array) { FailSession("Invalid mining row."); return; }
            using var row = mining[i].AsGodotArray();
            if (!AsteroidMiningCodec.TryDecode(row, out var state) || state.Id != instances[i].InstanceId || state.Generation != generation)
            { FailSession("Invalid mining identity or generation."); return; }
            var slot = index * AsteroidBaselineProtocol.RowsPerChunk + i;
            if (field.Mining[slot].Id != 0 && field.Mining[slot] != state)
            { FailSession("Conflicting duplicate mining row."); return; }
            field.Mining[slot] = state;
        }
        var result = field.Collector.Chunk(1, session, epoch, index, instances);
        if (result == AsteroidBaselineAdmission.Rejected) { FailSession(field.Collector.Error); return; }
        if (result != AsteroidBaselineAdmission.Complete) return;
        field.Installing = true;
        _fieldInstallQueue.Enqueue(((int)id, field));
        DrainAsteroidInstallations();
    }

    private async void DrainAsteroidInstallations()
    {
        if (_fieldInstallWorker) return;
        _fieldInstallWorker = true;
        try
        {
            while (!_stopped && _fieldInstallQueue.TryDequeue(out var pending))
                await InstallIncomingAsteroidField(pending.Id, pending.Field);
        }
        finally { _fieldInstallWorker = false; }
    }

    private async Task InstallIncomingAsteroidField(int id, IncomingAsteroidField field)
    {
        if (_stopped || !IsInsideTree() || field.Cancellation.IsCancellationRequested) return;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (_stopped || !IsInsideTree() || !_incomingFields.TryGetValue(id, out var current) || !ReferenceEquals(current, field) ||
            field.Collector.Completed is not { } baseline || baseline.Session != SynchronizationCoordinator?.Session) return;
        try
        {
            var next = 1L;
            foreach (var instance in baseline.Instances) next = Math.Max(next, checked(instance.InstanceId + 1));
            var fields = new AsteroidFieldRecord[baseline.Fields.Count];
            var instances = new AsteroidInstanceRecord[baseline.Instances.Count];
            for (var i = 0; i < fields.Length; i++) fields[i] = baseline.Fields[i];
            for (var i = 0; i < instances.Length; i++) instances[i] = baseline.Instances[i];
            var assets = AsteroidPreparation.Current!;
            await GameWorld.InstallAsteroidFieldAsync(assets, new AsteroidFieldLayout(0, next, fields, instances), field.Mining,
                async () => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame), field.Cancellation.Token);
            if (_stopped || !_incomingFields.TryGetValue(id, out current) || !ReferenceEquals(current, field) ||
                baseline.Session != SynchronizationCoordinator?.Session) return;
            GameWorld.SetAsteroidFieldDeadline(id, field.Deadline);
            field.Installed = true;
            field.Installing = false;
            if (RpcId(1, nameof(ReceiveAsteroidFieldInstalled), baseline.Session.ToString("N"), id, field.Generation, field.Epoch) != Error.Ok)
                FailSession("Asteroid installation acknowledgement failed.");
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { FailSession("Asteroid field installation failed: " + error.Message); }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveAsteroidFieldChanges(Godot.Collections.Array packet)
    {
        if (!CanReceiveAsteroidFields() || IsObsoleteAsteroidSession(packet, FieldDelta.Session)) return;
        if (packet.Count != FieldDelta.Length || packet[FieldDelta.Session].VariantType != Variant.Type.String ||
            !AsteroidMiningCodec.Integer(packet[FieldDelta.Field], 1, int.MaxValue, out var id) ||
            !AsteroidMiningCodec.Integer(packet[FieldDelta.Generation], 1, long.MaxValue - 1, out var generation) ||
            !AsteroidMiningCodec.Integer(packet[FieldDelta.Epoch], 1, long.MaxValue - 1, out var epoch) ||
            !AsteroidMiningCodec.Integer(packet[FieldDelta.Deadline], -1, long.MaxValue - 1, out var deadline) || packet[FieldDelta.Mining].VariantType != Variant.Type.Array)
        { FailSession("Invalid asteroid field update."); return; }
        if (packet[FieldDelta.Session].AsString() != SynchronizationCoordinator!.SessionWireIdentity || !_incomingFields.TryGetValue((int)id, out var field) ||
            field.Generation != generation || field.Epoch != epoch || !field.Installed) return;
        using var rows = packet[FieldDelta.Mining].AsGodotArray();
        if (rows.Count > AsteroidBaselineProtocol.RowsPerChunk) { FailSession("Oversized asteroid update."); return; }
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].VariantType != Variant.Type.Array) { FailSession("Invalid asteroid update row."); return; }
            using var row = rows[i].AsGodotArray();
            if (!AsteroidMiningCodec.TryDecode(row, out var state) || state.Generation != generation ||
                !GameWorld.TryGetAsteroidIdentity(state.Id, out var stateField, out var stateGeneration, out _) ||
                stateField != id || stateGeneration != generation) { FailSession("Invalid asteroid mining state."); return; }
            for (var previous = 0; previous < i; previous++)
                if (field.Delta[previous].Id == state.Id) { FailSession("Duplicate asteroid update slot."); return; }
            field.Delta[i] = state;
        }
        for (var i = 0; i < rows.Count; i++) GameWorld.ApplyAsteroidMining(field.Delta[i]);
        GameWorld.SetAsteroidFieldDeadline((int)id, deadline);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveAsteroidFieldInstalled(string session, int id, long generation, long epoch)
    {
        var peer = Multiplayer.GetRemoteSenderId();
        if (!IsHost() || session != SynchronizationCoordinator?.SessionWireIdentity || !_asteroidPeers.TryGetValue(peer, out var interest) ||
            !interest.Fields.TryGetValue(id, out var field) || field.Generation != generation || field.Baseline.BaselineId != epoch) return;
        field.Admission.AcknowledgeInstallation();
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private async void ReceiveAsteroidFieldSynchronized(string session, int id, long generation, long epoch)
    {
        if (!CanReceiveAsteroidFields() || session != SynchronizationCoordinator!.SessionWireIdentity ||
            !_incomingFields.TryGetValue(id, out var field) || field.Generation != generation || field.Epoch != epoch ||
            !field.Installed || field.Synchronized) return;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (_stopped || !IsInsideTree() || session != SynchronizationCoordinator?.SessionWireIdentity ||
            !_incomingFields.TryGetValue(id, out var current) || !ReferenceEquals(current, field) ||
            field.Cancellation.IsCancellationRequested || !GameWorld.MarkAsteroidFieldSynchronized(id, generation)) return;
        field.Synchronized = true;
        if (RpcId(1, nameof(ReceiveAsteroidFieldReady), session, id, generation, epoch) != Error.Ok)
        { FailSession("Asteroid catch-up acknowledgement failed."); return; }
        CheckAsteroidInterestReady();
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveAsteroidFieldReady(string session, int id, long generation, long epoch)
    {
        var peer = Multiplayer.GetRemoteSenderId();
        if (!IsHost() || session != SynchronizationCoordinator?.SessionWireIdentity || !_asteroidPeers.TryGetValue(peer, out var interest) ||
            !interest.Fields.TryGetValue(id, out var field) || field.Generation != generation || field.Baseline.BaselineId != epoch) return;
        field.Admission.AcknowledgeSynchronization();
    }

    private void CheckAsteroidInterestReady()
    {
        _hasAsteroidBaseline = _clientInterestEpoch > 0;
        foreach (var id in _expectedFields)
            if (!_incomingFields.TryGetValue(id, out var field) || !field.Synchronized) { _hasAsteroidBaseline = false; break; }
        if (!_hasAsteroidBaseline) return;
        RpcId(1, nameof(ReceiveAsteroidInterestReady), SynchronizationCoordinator!.SessionWireIdentity, _clientInterestEpoch);
        TryConfirmSpawnReady();
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveAsteroidInterestReady(string session, long epoch)
    {
        var peer = Multiplayer.GetRemoteSenderId();
        if (!IsHost() || session != SynchronizationCoordinator?.SessionWireIdentity || !_asteroidPeers.TryGetValue(peer, out var interest) || epoch != interest.Epoch) return;
        foreach (var field in interest.Fields.Values) if (!field.Admission.Ready) return;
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
        _asteroidPeers.Remove(peer);
        _asteroidReadyPeers.Remove(peer);
    }

    private void ClearAsteroids()
    {
        ClearWorldResources();
        if (_asteroidEventsBound)
        {
            GameWorld.AsteroidFieldRegenerated -= OnAsteroidFieldRegenerated;
            GameWorld.AsteroidMiningChanged -= OnAsteroidMiningChanged;
        }
        _asteroidEventsBound = _hasAsteroidBaseline = _spawnReadySent = false;
        _asteroidPeers.Clear();
        foreach (var field in _incomingFields.Values) field.Cancellation.Cancel();
        _incomingFields.Clear();
        _fieldInstallQueue.Clear();
        _fieldAdmissionHistory.Clear();
        _expectedFields.Clear();
        _asteroidReadyPeers.Clear();
        _fieldRemovals.Clear();
        _nextAsteroidEpoch = _clientInterestEpoch = 0;
        _lastAsteroidPublicationTick = -1;
    }
}
