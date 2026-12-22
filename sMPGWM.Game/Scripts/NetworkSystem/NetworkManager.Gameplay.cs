using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ShipSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private readonly Dictionary<int, ActivationHistory> _abilityResults = new();
    private GameplaySimulation? _simulation;
    public GameplaySimulation GameplaySimulation
    {
        get => _simulation ??= new GameplaySimulation(GameWorld, AbilityRuntime);
        init => _simulation = value;
    }
    private string _pendingCaster = "";
    private long _pendingGeneration;
    private long _nextRequest;
    private (long Request, int Caster, long Generation) _localHold;
    public AbilityRuntime AbilityRuntime { get; init; } = null!;
    public event Action<AbilityActivationResult>? AbilityFeedback;
    internal event Action<ShipController, long>? PurgeReceived;
    private readonly (int Target, long Tick)[] _stagedPurges =
        new (int, long)[AbilityCommandProcessor.Capacity * SimulationTiming.StepsPerNetworkTick];
    private int _stagedPurgeCount;

    // An idle ship can go several seconds without a gameplay delta.
    internal long AbilityPresentationTick(long confirmedTick) =>
        SynchronizationCoordinator is { } sync && !GameWorld.AuthoritativeItems && _clientJoin.Phase == ClientJoinPhase.Ready
            ? Math.Max(confirmedTick, (long)sync.HostEstimate) : confirmedTick;

    public void ActivateAbility(string ability, string targetEntity, string slot, long source)
        => ActivateAbility(ability, targetEntity, AbilitySource.Equipment(slot, source));

    public void ActivateAbility(string ability, string targetEntity, AbilitySource source, Vector2? destination = null)
    {
        if (_stopped || SynchronizationCoordinator == null || !source.IsValid ||
            GameWorld.LocalParticipant is not { ControlledShip: { } ship } owner ||
            !IsHost() && (_clientJoin.Phase != ClientJoinPhase.Ready || !ItemBaselineReady)) return;
        if (!FlushAbilitySelection()) return;
        var caster = GetNetworkEntityIndex(ship.EntityId);
        var target = GetNetworkEntityIndex(targetEntity);
        if (caster == 0 || target == 0)
        {
            AbilityFeedback?.Invoke(MissingAbilityTarget(ability, source.Kind));
            return;
        }
        _pendingCaster = ship.EntityId; _pendingGeneration = owner.ControlGeneration;
        var request = ++_nextRequest;
        if (AbilityRuntime.GameplayCatalogues.AbilityDefinitions.TryGetPlan(ability, out var plan) &&
            plan.Definition.Activation == ActivationKind.Hold)
            _localHold = (request, caster, owner.ControlGeneration);
        AbilityFeedback?.Invoke(AbilityActivationResult.Pending);
        var point = destination.GetValueOrDefault();
        if (IsHost()) QueueAbility(1, SynchronizationCoordinator.SessionWireIdentity, request, caster, owner.ControlGeneration,
            target, ability, source.Key, source.Entity, (int)source.Kind, destination.HasValue, point.X, point.Y);
        else if (RpcId(1, nameof(RequestAbility), SynchronizationCoordinator.SessionWireIdentity, request, caster,
                     owner.ControlGeneration, target, AbilityRuntime.GameplayCatalogues.AbilityDefinitions.GetIndexById(ability),
                     AbilitySelectionCodec.SourceIndex(source.Kind, source.Key), source.Entity, (int)source.Kind,
                     destination.HasValue, point.X, point.Y) != Error.Ok)
            AbilityFeedback?.Invoke(AbilityActivationResult.SendFailed);
    }

    private AbilityActivationResult MissingAbilityTarget(string ability, AbilitySourceKind kind) =>
        AbilityRuntime.GameplayCatalogues.AbilityDefinitions.TryGetById(ability, out var definition)
            ? AbilityEligibility.InvalidTarget(definition.Targets, kind == AbilitySourceKind.Consumable)
            : AbilityActivationResult.UnknownAbility;

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestAbility(string session, long request, int caster, long generation, int target,
        int ability, int slot, long source, int sourceKind, bool hasPoint, float x, float y)
    {
        if (!AbilitySelectionCodec.Resolve(ability, sourceKind, slot, out var selection)) return;
        QueueAbility(Multiplayer.GetRemoteSenderId(), session, request, caster, generation, target,
            selection.AbilityId, selection.Key, source, sourceKind, hasPoint, x, y);
    }

    private void QueueAbility(int peer, string session, long request, int caster, long generation, int target,
        string ability, string slot, long source, int sourceKind, bool hasPoint, float x, float y)
    {
        var origin = new AbilitySource((AbilitySourceKind)sourceKind, slot, source);
        if (!IsHost() || !MovementReady(peer) || SynchronizationCoordinator == null || session != SynchronizationCoordinator.SessionWireIdentity ||
            request <= 0 || caster <= 0 || target <= 0 || !float.IsFinite(x) || !float.IsFinite(y) ||
            (hasPoint ? target != caster : x != 0 || y != 0) || ability.Length is < 1 or > 64 || !origin.IsValid ||
            ResolveNetworkEntity(caster) is not { } casterEntity || !GameWorld.Players.TryGetValue(peer, out var owner) ||
            owner.ControlledShip?.EntityId != casterEntity || owner.ControlGeneration != generation) return;
        if (!_abilityResults.TryGetValue(peer, out var history)) _abilityResults.Add(peer, history = new());
        AbilityRuntime.GameplayCatalogues.AbilityDefinitions.TryGetPlan(ability, out var plan);
        var orb = target == caster && origin.Kind == AbilitySourceKind.Equipment && plan?.Effect is DeployOrbEffect;
        if (!history.Admit(request, SynchronizationCoordinator.CompletedTick, out var result,
                orb ? source : 0, orb ? ability : null, orb && hasPoint))
        { ReplyAbility(peer, request, result); return; }
        if (ResolveNetworkEntity(target) is not { } targetEntity || !GameWorld.Entities.ContainsKey(targetEntity))
        {
            CompleteAbility(peer, request, MissingAbilityTarget(ability, origin.Kind));
            return;
        }
        if (GameplaySimulation.AbilityCommandProcessor.Count >= AbilityCommandProcessor.Capacity)
        {
            CompleteAbility(peer, request, AbilityActivationResult.Busy);
            return;
        }
        GameplaySimulation.AbilityCommandProcessor.Enqueue((peer, request, casterEntity, generation, targetEntity, ability, origin), hasPoint ? new Vector2(x, y) : null);
        if (plan?.Definition.Activation == ActivationKind.Hold) history.HeldRequest = request;
    }

    internal void ReleaseHeldAbility()
    {
        var hold = _localHold;
        _localHold = default;
        if (hold.Request == 0 || _stopped || SynchronizationCoordinator == null) return;
        var session = SynchronizationCoordinator.SessionWireIdentity;
        if (IsHost()) QueueAbilityRelease(1, session, hold.Request, hold.Caster, hold.Generation);
        else if (RpcId(1, MethodName.RequestAbilityRelease, session, hold.Request, hold.Caster, hold.Generation) != Error.Ok)
            FailSession("Ability release send failed.");
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestAbilityRelease(string session, long request, int caster, long generation) =>
        QueueAbilityRelease(Multiplayer.GetRemoteSenderId(), session, request, caster, generation);

    internal void QueueAbilityRelease(int peer, string session, long request, int caster, long generation)
    {
        if (_stopped || !IsHost() || SynchronizationCoordinator == null || session != SynchronizationCoordinator.SessionWireIdentity ||
            request <= 0 || caster <= 0 || !_abilityResults.TryGetValue(peer, out var history) || history.HeldRequest != request ||
            !GameWorld.Players.TryGetValue(peer, out var owner) || owner.ControlGeneration != generation ||
            owner.ControlledShip is not { } ship || ResolveNetworkEntity(caster) != ship.EntityId) return;
        history.HeldRequest = 0;
        GameplaySimulation.AbilityCommandProcessor.Release(peer, request, ship.EntityId, generation);
    }

    public void PublishGameplay(long tick)
    {
        if (!IsHost() || tick % SimulationTiming.StepsPerNetworkTick != 0) return;
        PublishWorldResources();
        PublishAsteroidDiscovery();
        PublishWorldTopology();
        PublishStationDocking();
        PublishTrading();
        PublishCrafting();
        PublishItemChanges();
        // A hit can break cloak. Apply visibility changes before the shooter checks the target.
        PublishGameplayDeltas();
        PublishWeaponStates(tick);
        PublishConsumableUses();
        PublishPurges();
        PublishScannerSummaries();
    }

    internal void StagePurge(ShipController target, long tick)
    {
        if (!IsHost() || SynchronizationCoordinator == null || tick <= WeaponBaselineCutoff) return;
        var index = GetNetworkEntityIndex(target.EntityId);
        if (index <= 0) return;
        PurgeReceived?.Invoke(target, tick);
        if (_stagedPurgeCount == _stagedPurges.Length) PublishPurges();
        _stagedPurges[_stagedPurgeCount++] = (index, tick);
    }

    private void PublishPurges()
    {
        if (_stagedPurgeCount == 0) return;
        var session = SynchronizationCoordinator!.SessionWireIdentity;
        foreach (var (peer, join) in _joins.Snapshot())
        {
            if (join.Phase != PeerJoinPhase.Ready || !CanSendToPeer(peer)) continue;
            for (var i = 0; i < _stagedPurgeCount; i++)
            {
                var (target, tick) = _stagedPurges[i];
                RpcId(peer, MethodName.ReceivePurge, (ReadOnlySpan<Variant>)[session, target, tick]);
            }
        }
        _stagedPurgeCount = 0;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceivePurge(string session, int target, long tick)
    {
        if (!IsHostMessage() || _clientJoin.Phase != ClientJoinPhase.Ready || SynchronizationCoordinator is not { } sync ||
            session != sync.SessionWireIdentity || tick <= WeaponBaselineCutoff || tick > sync.HostEstimate + 32 ||
            ResolveNetworkEntity(target) is not { } entity || !GameWorld.Entities.TryGetValue(entity, out var ship)) return;
        PurgeReceived?.Invoke(ship, tick);
    }

    internal void CompleteAbility(int peer, long request, AbilityActivationResult result)
    {
        if (_abilityResults.TryGetValue(peer, out var history)) history.Complete(request, result);
        ReplyAbility(peer, request, result);
    }

    private readonly ShipSystem.ShipGameplaySyncState _gameplayCapture = new();

    private Godot.Collections.Array GameplaySnapshot()
    {
        var rows = new Godot.Collections.Array();
        foreach (var ship in GameWorld.Ships)
        {
            ship.CaptureGameplaySyncState(_gameplayCapture);
            // A baseline between network ticks can contain an effect that ends before the next delta.
            if (_gameplayPublishers.TryGetValue(ship.EntityId, out var publisher) &&
                publisher.PublishedRevision != _gameplayCapture.Revision) publisher.Invalidate();
            using var row = GameplaySnapshotCodec.Encode(ship.EntityId, _gameplayCapture, AbilityRuntime.GameplayCatalogues, GetNetworkEntityIndex);
            row[0] = GetNetworkEntityIndex(ship.EntityId);
            rows.Add(row);
        }
        return rows;
    }

    private bool ApplyGameplay(Array rows, bool requireComplete)
    {
        using var decodedRows = new Array();
        foreach (var value in rows)
        {
            if (value.VariantType != Variant.Type.Array) return false;
            using var row = value.AsGodotArray();
            if (row.Count != GameplaySnapshotCodec.FieldCount || row[0].VariantType != Variant.Type.Int || row[0].AsInt64() is <= 0 or > int.MaxValue ||
                ResolveNetworkEntity(row[0].AsInt32()) is not { } entity) return false;
            using var copy = row.Duplicate();
            copy[0] = entity;
            decodedRows.Add(copy);
        }
        if (!GameplaySnapshotCodec.TryDecode(decodedRows, AbilityRuntime.GameplayCatalogues, out var entries, ResolveNetworkEntity)) return false;
        if (requireComplete)
        {
            if (entries.Length != GameWorld.Entities.Count) return false;
            foreach (var entry in entries)
                if (!GameWorld.Entities.ContainsKey(entry.Entity)) return false;
        }
        foreach (var entry in entries)
            if (GameWorld.Entities.TryGetValue(entry.Entity, out var candidate) && !candidate.ValidateGameplaySyncState(entry, AbilityRuntime.GameplayCatalogues)) return false;
        foreach (var entry in entries)
            if (GameWorld.Entities.TryGetValue(entry.Entity, out var ship))
                ship.ApplyGameplaySyncState(entry, presentDestruction: !requireComplete, definitions: AbilityRuntime.GameplayCatalogues);
        SeedGameplayDeltas(entries);
        return true;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveGameplay(string session, Godot.Collections.Array rows)
    {
        if (IsHostMessage() && _clientJoin.HasWorld && session == SynchronizationCoordinator!.SessionWireIdentity &&
            !ApplyGameplay(rows, _clientJoin.Phase != ClientJoinPhase.Ready))
            FailSession("Invalid gameplay snapshot.");
    }
    private void ReplyAbility(int peer, long request, AbilityActivationResult result)
    {
        if (peer == 1)
        {
            if (request == _nextRequest && GameWorld.LocalParticipant?.ControlledShip?.EntityId == _pendingCaster &&
                GameWorld.LocalParticipant.ControlGeneration == _pendingGeneration) AbilityFeedback?.Invoke(result);
        }
        else RpcId(peer, nameof(AbilityResult), SynchronizationCoordinator!.SessionWireIdentity, request, (int)result);
    }
    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AbilityResult(string session, long request, int result)
    {
        if (IsHostMessage() && session == SynchronizationCoordinator!.SessionWireIdentity && request == _nextRequest &&
            Enum.IsDefined((AbilityActivationResult)result) &&
            GameWorld.LocalParticipant?.ControlledShip?.EntityId == _pendingCaster &&
            GameWorld.LocalParticipant.ControlGeneration == _pendingGeneration)
            AbilityFeedback?.Invoke((AbilityActivationResult)result);
    }
    private void ClearGameplay()
    {
        _localHold = default;
        _pendingAbilitySelection = null;
        _simulation?.Dispose(); _abilityResults.Clear(); AbilityFeedback = null;
        PurgeReceived = null;
        ClearGameplayDeltas();
        AbilityRuntime?.Dispose();
    }
}
