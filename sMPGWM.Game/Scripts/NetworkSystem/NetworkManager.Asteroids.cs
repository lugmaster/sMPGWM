using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.UniverseSystem;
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

    private Godot.Collections.Array? _asteroidMiningWire, _asteroidDeltaWire;

    private sealed class PeerAsteroidInterest
    {
        internal readonly Dictionary<int, OutgoingAsteroidField> Fields = new();
        internal readonly List<int> Relevant = new();
        internal long Epoch;
        internal int NextField;
        internal Vector2I Chunk;
        internal long IndexRevision = -1;
        internal bool HasShip;
    }

    private sealed class OutgoingAsteroidField
    {
        internal required AsteroidBaseline Baseline;
        internal required long Generation;
        internal required long Deadline;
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
        internal readonly AsteroidIncomingAdmission Admission = new();
        internal readonly CancellationTokenSource Cancellation = new();
        internal readonly AsteroidMiningSnapshot[] Delta = new AsteroidMiningSnapshot[AsteroidBaselineProtocol.RowsPerChunk];

        internal void Cancel()
        {
            Admission.Cancel();
            Cancellation.Cancel();
        }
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
        RemovePeerAsteroids(peer);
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
            var interest = pair.Value;
            var now = Time.GetTicksMsec();
            foreach (var field in interest.Fields.Values)
            {
                if (GameWorld.IsAsteroidFieldRegenerating(field.Baseline.Fields[0].FieldId)) continue;
                if (HasAsteroidAdmissionTimedOut(field, now, NetworkStartupData.ConnectionTimeoutMs))
                { RejectJoin(pair.Key, "Asteroid field admission stalled."); return; }
            }
            var budget = GameConfig.AsteroidTransferChunksPerTick;
            while (budget-- > 0 && TrySelectAsteroidTransfer(interest, out var field))
            {
                var chunks = AsteroidBaselineProtocol.ChunkCount(field.Baseline.Instances.Count);
                if (field.NextChunk < chunks)
                {
                    field.Admission.BeginTransmission();
                    var index = field.NextChunk++;
                    using var layout = AsteroidBaselineCodec.EncodeChunk(field.Baseline, index);
                    var mining = _asteroidMiningWire ??= new Godot.Collections.Array();
                    var first = index * AsteroidBaselineProtocol.RowsPerChunk;
                    var count = Math.Min(field.Baseline.Instances.Count - first, AsteroidBaselineProtocol.RowsPerChunk);
                    mining.Resize(count * AsteroidMiningCodec.Stride);
                    for (var i = 0; i < count; i++)
                        AsteroidMiningCodec.Write(mining, i * AsteroidMiningCodec.Stride,
                            GameWorld.GetAsteroidMiningState(field.Baseline.Instances[first + i].InstanceId).Snapshot);
                    using var packet = new Godot.Collections.Array { field.Baseline.Fields[0].FieldId,
                        field.Generation, layout, mining };
                    if (RpcId(pair.Key, nameof(ReceiveAsteroidFieldChunk), packet) != Error.Ok)
                    { RejectJoin(pair.Key, "Asteroid field transfer failed."); return; }
                    if (field.NextChunk == chunks) field.Admission.CompleteTransmission(now);
                }
                else if (!SendAsteroidFieldChanges(pair.Key, field)) return;
            }
            foreach (var field in interest.Fields.Values)
                if (!GameWorld.IsAsteroidFieldRegenerating(field.Baseline.Fields[0].FieldId) &&
                    GameWorld.IsAsteroidFieldReady(field.Baseline.Fields[0].FieldId) &&
                    field.Admission.TrySendSynchronization(field.Dirty.Count, now))
                {
                    if (RpcId(pair.Key, nameof(ReceiveAsteroidFieldSynchronized), SynchronizationCoordinator.SessionWireIdentity,
                            field.Baseline.Fields[0].FieldId, field.Generation, field.Baseline.BaselineId) != Error.Ok)
                    { RejectJoin(pair.Key, "Asteroid catch-up barrier failed."); return; }
                }
        }
    }

    private static bool HasAsteroidAdmissionTimedOut(OutgoingAsteroidField field, ulong now, int timeoutMilliseconds) =>
        field.Admission.HasTimedOut(now, timeoutMilliseconds);

    private bool TrySelectAsteroidTransfer(PeerAsteroidInterest interest, out OutgoingAsteroidField field)
    {
        for (var visited = 0; visited < interest.Relevant.Count; visited++)
        {
            if (interest.NextField >= interest.Relevant.Count) interest.NextField = 0;
            var id = interest.Relevant[interest.NextField++];
            if (!interest.Fields.TryGetValue(id, out field!) || GameWorld.IsAsteroidFieldRegenerating(id)) continue;
            if (field.NextChunk < AsteroidBaselineProtocol.ChunkCount(field.Baseline.Instances.Count) ||
                field.Admission.Installed && field.Dirty.Count > 0) return true;
        }
        field = null!;
        return false;
    }

    private bool UpdateAsteroidInterest(int peer, PeerAsteroidInterest interest, bool initial)
    {
        var ship = GameWorld.Players.TryGetValue(peer, out var owner) ? owner.ControlledShip : null;
        var hasShip = ship != null;
        var chunk = hasShip ? UniverseChunkCoordinator.ChunkAt(ship!.Position) : default;
        if (!initial && interest.HasShip == hasShip && interest.Chunk == chunk &&
            interest.IndexRevision == GameWorld.AsteroidFieldIndexRevision) return true;
        interest.HasShip = hasShip;
        interest.Chunk = chunk;
        interest.IndexRevision = GameWorld.AsteroidFieldIndexRevision;
        interest.Relevant.Clear();
        if (hasShip) GameWorld.GetRelevantAsteroidFields(ship!.Position, interest.Relevant);
        var changed = initial;
        _fieldRemovals.Clear();
        foreach (var id in interest.Fields.Keys)
            if (!interest.Relevant.Contains(id)) _fieldRemovals.Add(id);
        foreach (var id in _fieldRemovals)
        {
            interest.Fields[id].Admission.Cancel();
            interest.Fields.Remove(id);
            changed = true;
        }
        foreach (var id in interest.Relevant)
            if (!interest.Fields.ContainsKey(id))
            {
                if (GameWorld.IsAsteroidFieldRegenerating(id)) { interest.IndexRevision = -1; continue; }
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
        var generation = GameWorld.GetAsteroidFieldGeneration(id);
        var baseline = GameWorld.CaptureAsteroidBaseline(id, SynchronizationCoordinator!.Session, checked(++_nextAsteroidEpoch));
        var field = new OutgoingAsteroidField { Baseline = baseline,
            Generation = generation, Deadline = GameWorld.GetAsteroidFieldDeadline(id) };
        if (interest.Fields.TryGetValue(id, out var previous)) previous.Admission.Cancel();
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

    private bool SendAsteroidFieldChanges(int peer, OutgoingAsteroidField field)
    {
        var rows = _asteroidMiningWire ??= new Godot.Collections.Array();
        var count = Math.Min(field.Dirty.Count, AsteroidBaselineProtocol.RowsPerChunk);
        rows.Resize(count * AsteroidMiningCodec.Stride);
        field.SentDirty.Clear();
        foreach (var id in field.Dirty)
        {
            AsteroidMiningCodec.Write(rows, field.SentDirty.Count * AsteroidMiningCodec.Stride, GameWorld.GetAsteroidMiningState(id).Snapshot);
            field.SentDirty.Add(id);
            if (field.SentDirty.Count == count) break;
        }
        var packet = _asteroidDeltaWire;
        if (packet == null)
        {
            packet = new Godot.Collections.Array();
            packet.Resize(FieldDelta.Length);
            packet[FieldDelta.Session] = SynchronizationCoordinator!.SessionWireIdentity;
            packet[FieldDelta.Mining] = rows;
            _asteroidDeltaWire = packet;
        }
        packet[FieldDelta.Field] = field.Baseline.Fields[0].FieldId;
        packet[FieldDelta.Generation] = field.Generation;
        packet[FieldDelta.Epoch] = field.Baseline.BaselineId;
        packet[FieldDelta.Deadline] = GameWorld.GetAsteroidFieldDeadline(field.Baseline.Fields[0].FieldId);
        if (RpcId(peer, nameof(ReceiveAsteroidFieldChanges), packet) != Error.Ok)
        { RejectJoin(peer, "Asteroid mining update failed."); return false; }
        foreach (var id in field.SentDirty) field.Dirty.Remove(id);
        field.SentDirty.Clear();
        return true;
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
        ReportInitialization("Network: receiving initial nearby asteroid fields and mining state");
        _expectedFields.Clear();
        foreach (var value in ids)
            if (!AsteroidMiningCodec.Integer(value, 1, int.MaxValue, out var id) || !_expectedFields.Add((int)id))
            { FailSession("Invalid asteroid interest set."); return; }
        _clientInterestEpoch = epoch;
        if (_clientJoin.Phase == ClientJoinPhase.AwaitingCompletion) _spawnReadySent = false;
        _fieldRemovals.Clear();
        foreach (var pair in _incomingFields)
            if (pair.Value.Epoch <= epoch && !_expectedFields.Contains(pair.Key)) _fieldRemovals.Add(pair.Key);
        foreach (var id in _fieldRemovals)
        {
            _incomingFields[id].Cancel();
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
        if (session != SynchronizationCoordinator!.Session ||
            !_fieldAdmissionHistory.TryBegin((int)id, generation, epoch, _clientInterestEpoch, _expectedFields.Contains((int)id))) return;
        if (!AsteroidPopulationValidator.MatchesDescriptor(fields[0], GameWorld.AsteroidFieldDescriptors))
        { FailSession("Asteroid admission differs from its immutable descriptor."); return; }
        if (_incomingFields.TryGetValue((int)id, out var old))
        {
            if (epoch <= old.Epoch) return;
            old.Cancel();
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
            generation != field.Generation || epoch != field.Epoch || field.Admission.Phase != AsteroidIncomingAdmissionPhase.Collecting) return;
        using var mining = packet[FieldChunk.Mining].AsGodotArray();
        if (mining.Count != instances.Length * AsteroidMiningCodec.Stride ||
            index * AsteroidBaselineProtocol.RowsPerChunk + instances.Length > field.Mining.Length)
        { FailSession("Incomplete asteroid mining chunk."); return; }
        for (var i = 0; i < instances.Length; i++)
        {
            if (!AsteroidMiningCodec.TryDecode(mining, i * AsteroidMiningCodec.Stride, out var state) || state.Id != instances[i].InstanceId || state.Generation != generation)
            { FailSession("Invalid mining identity or generation."); return; }
            var slot = index * AsteroidBaselineProtocol.RowsPerChunk + i;
            if (field.Mining[slot].Id != 0 && field.Mining[slot] != state)
            { FailSession("Conflicting duplicate mining row."); return; }
            field.Mining[slot] = state;
        }
        var result = field.Collector.Chunk(1, session, epoch, index, instances);
        if (result == AsteroidBaselineAdmission.Rejected) { FailSession(field.Collector.Error); return; }
        if (result != AsteroidBaselineAdmission.Complete) return;
        if (!field.Admission.TryQueue()) return;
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
        if (!OwnsIncomingAsteroidField(id, field) ||
            field.Collector.Completed is not { } baseline || !field.Admission.TryInstall()) return;
        try
        {
            var next = 1L;
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            for (var i = 0; i < baseline.Instances.Count; i++)
            {
                next = Math.Max(next, checked(baseline.Instances[i].InstanceId + 1));
                if ((i + 1) % GameConfig.AsteroidAdmissionRowsPerFrame != 0 &&
                    System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds < GameConfig.AsteroidPreparationBudgetMs) continue;
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (!OwnsIncomingAsteroidField(id, field)) throw new OperationCanceledException();
                start = System.Diagnostics.Stopwatch.GetTimestamp();
            }
            var assets = AsteroidPreparation.Current!;
            await GameWorld.InstallAsteroidFieldAsync(assets, AsteroidFieldLayout.FromBaseline(baseline, next), field.Mining,
                async () => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame), field.Cancellation.Token);
            if (!OwnsIncomingAsteroidField(id, field)) return;
            GameWorld.SetAsteroidFieldDeadline(id, field.Deadline);
            if (!field.Admission.CompleteInstallation()) return;
            if (RpcId(1, nameof(ReceiveAsteroidFieldInstalled), baseline.Session.ToString("N"), id, field.Generation, field.Epoch) != Error.Ok)
                FailSession("Asteroid installation acknowledgement failed.");
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            if (OwnsIncomingAsteroidField(id, field))
            {
                Log.Error($"Asteroid field installation failed: field={id}.", error);
                FailSession("Asteroid field installation failed: " + error.Message);
            }
        }
    }

    private bool OwnsIncomingAsteroidField(int id, IncomingAsteroidField field) =>
        !_stopped && IsInsideTree() && !field.Cancellation.IsCancellationRequested &&
        _incomingFields.TryGetValue(id, out var current) && ReferenceEquals(current, field) &&
        field.Collector.Completed?.Session == SynchronizationCoordinator?.Session;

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
            field.Generation != generation || field.Epoch != epoch || !field.Admission.AcceptsChanges) return;
        using var rows = packet[FieldDelta.Mining].AsGodotArray();
        if (rows.Count % AsteroidMiningCodec.Stride != 0 || rows.Count > AsteroidBaselineProtocol.RowsPerChunk * AsteroidMiningCodec.Stride)
        { FailSession("Invalid asteroid update length."); return; }
        var count = rows.Count / AsteroidMiningCodec.Stride;
        for (var i = 0; i < count; i++)
        {
            if (!AsteroidMiningCodec.TryDecode(rows, i * AsteroidMiningCodec.Stride, out var state) || state.Generation != generation ||
                !GameWorld.TryGetAsteroidIdentity(state.Id, out var stateField, out var stateGeneration, out _) ||
                stateField != id || stateGeneration != generation) { FailSession("Invalid asteroid mining state."); return; }
            for (var previous = 0; previous < i; previous++)
                if (field.Delta[previous].Id == state.Id) { FailSession("Duplicate asteroid update slot."); return; }
            field.Delta[i] = state;
        }
        for (var i = 0; i < count; i++) GameWorld.ApplyAsteroidMining(field.Delta[i]);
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
            !field.Admission.TrySynchronize()) return;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (_stopped || !IsInsideTree() || session != SynchronizationCoordinator?.SessionWireIdentity ||
            !_incomingFields.TryGetValue(id, out var current) || !ReferenceEquals(current, field) ||
            field.Cancellation.IsCancellationRequested || !GameWorld.MarkAsteroidFieldSynchronized(id, generation)) return;
        if (!field.Admission.CompleteSynchronization()) return;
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
            if (!_incomingFields.TryGetValue(id, out var field) || !field.Admission.Ready) { _hasAsteroidBaseline = false; break; }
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
        if (_stopped || _spawnReadySent || !_hasAsteroidBaseline || !_hasResourceBaseline || !_hasDockingBaseline || !_hasItemBaseline || !_hasEntityMap || !_hasWalletBaseline ||
            _clientJoin.Phase != ClientJoinPhase.AwaitingCompletion || _clientJoin.Expired(Time.GetTicksMsec()) ||
            GameWorld.LocalParticipant is not { } owner) return;
        _spawnReadySent = true;
        if (RpcId(1, nameof(ConfirmSpawnReady), SynchronizationCoordinator!.SessionWireIdentity,
                owner.ControlledShip is { } controlled ? GetNetworkEntityIndex(controlled.EntityId) : 0,
                owner.ControlGeneration) != Error.Ok) FailSession("Spawn acknowledgement failed.");
    }

    private void RemovePeerAsteroids(int peer)
    {
        if (_asteroidPeers.Remove(peer, out var interest))
            foreach (var field in interest.Fields.Values) field.Admission.Cancel();
        _asteroidReadyPeers.Remove(peer);
    }

    private void ClearAsteroids()
    {
        ClearWorldResources();
        _asteroidDeltaWire?.Dispose();
        _asteroidMiningWire?.Dispose();
        _asteroidDeltaWire = _asteroidMiningWire = null;
        if (_asteroidEventsBound)
        {
            GameWorld.AsteroidFieldRegenerated -= OnAsteroidFieldRegenerated;
            GameWorld.AsteroidMiningChanged -= OnAsteroidMiningChanged;
        }
        _asteroidEventsBound = _hasAsteroidBaseline = _spawnReadySent = false;
        foreach (var interest in _asteroidPeers.Values)
            foreach (var field in interest.Fields.Values) field.Admission.Cancel();
        _asteroidPeers.Clear();
        foreach (var field in _incomingFields.Values) field.Cancel();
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
