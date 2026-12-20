using System;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    public const int ShotStagingCapacity = 256, PendingShotCapacity = 512;
    private static int ShotProfileCount => GameplayDefinitions.Current.WeaponPresentations.All.Count;
    private readonly AcceptedShot[] _stagedShots = new AcceptedShot[ShotStagingCapacity];
    private readonly AcceptedShot[] _decodedShots = new AcceptedShot[ShotEventCodec.MaxEvents];
    private readonly AcceptedShot[] _pendingShots = new AcceptedShot[PendingShotCapacity];
    private readonly byte[][] _shotPacketBuffers = CreateShotPacketBuffers();
    private readonly ShotSequenceWindow _shotSequences = new();
    private int _stagedShotCount, _pendingShotCount;
    private Guid _shotSession;
    public long WeaponBaselineCutoff { get; private set; } = -1;
    public int ShotStagingHighWater { get; private set; }
    public long ShotStagingDrops { get; private set; }
    public int PendingShotHighWater { get; private set; }
    public long PendingShotDrops { get; private set; }
    public long ShotBytesPublished { get; private set; }
    public long ShotDedupCapacityDrops => _shotSequences.CapacityDrops;
    public int ShotDedupHighWater => _shotSequences.HighWater;
    public event Action<AcceptedShot, ShipController?, double>? ShotReceived;
    public event Action<long>? ShotPresentationCleared;
    internal event Action<string>? WeaponFeedback;

    internal void ToggleWeaponSystems()
    {
        if (GameWorld.LocalParticipant?.ControlledShip is not { } ship) return;
        var runtime = ship.ShipRuntime;
        var remaining = runtime.WeaponReactivationTick - AbilityPresentationTick(runtime.AuthoritativeTick);
        if (!runtime.WeaponSystemsEnabled && remaining > 1)
            WeaponFeedback?.Invoke($"Weapons can restart in {remaining * GamePlaySystem.SimulationTiming.DeltaSeconds:0.0} s");
        SendWeaponSetting(TargetCategories.None, !runtime.WeaponSystemsEnabled);
    }

    internal bool SendWeaponSetting(TargetCategories category, bool enabled)
    {
        if (_stopped || SynchronizationCoordinator == null ||
            GameWorld.LocalParticipant is not { ControlledShip: { } ship } owner ||
            !IsHost() && (_clientJoin.Phase != ClientJoinPhase.Ready || !ItemBaselineReady)) return false;
        var index = GetNetworkEntityIndex(ship.EntityId);
        if (index <= 0) return false;
        var session = SynchronizationCoordinator.SessionWireIdentity;
        if (IsHost()) return QueueWeaponSetting(1, session, index, owner.ControlGeneration, (int)category, enabled);
        return RpcId(1, MethodName.RequestWeaponSetting, session, index, owner.ControlGeneration, (int)category, enabled) == Error.Ok;
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestWeaponSetting(string session, int entity, long generation, int category, bool enabled) =>
        QueueWeaponSetting(Multiplayer.GetRemoteSenderId(), session, entity, generation, category, enabled);

    internal bool QueueWeaponSetting(int peer, string session, int entity, long generation, int category, bool enabled)
    {
        if (_stopped || !IsHost() || SynchronizationCoordinator == null || session != SynchronizationCoordinator.SessionWireIdentity ||
            entity <= 0 || !GameWorld.Players.TryGetValue(peer, out var owner) || !MovementReady(peer) ||
            owner.ControlGeneration != generation || owner.ControlledShip is not { } ship ||
            ResolveNetworkEntity(entity) != ship.EntityId) return false;
        // A zero category controls power. Each checkbox changes only its own bit.
        if (category == 0)
        {
            if (ship.Docking.ControlsLocked || !ship.ShipRuntime.IsAlive) return false;
            owner.RequestedWeaponPower = enabled;
            return true;
        }
        if (category != (int)TargetCategories.Neutral && category != (int)TargetCategories.Allied) return false;
        var permissions = owner.RequestedAttackPermissions ?? ship.ShipRuntime.AttackPermissions;
        var flag = (TargetCategories)category;
        owner.RequestedAttackPermissions = enabled ? permissions | flag : permissions & ~flag;
        return true;
    }

    private static byte[][] CreateShotPacketBuffers()
    {
        var buffers = new byte[ShotEventCodec.MaxEvents][];
        for (var i = 0; i < buffers.Length; i++)
            buffers[i] = new byte[ShotEventCodec.HeaderBytes + (i + 1) * ShotEventCodec.EventBytes];
        return buffers;
    }

    public void StageShot(AcceptedShot shot)
    {
        if (!IsHost() || SynchronizationCoordinator == null || shot.Session != SynchronizationCoordinator.Session ||
            !ShotEventCodec.IsValid(shot, ShotProfileCount)) return;
        if (shot.IsTurret) ShotReceived?.Invoke(shot, null, shot.Tick);
        else if (ResolveNetworkEntity(shot.Entity) is { } entity && GameWorld.Entities.TryGetValue(entity, out var ship))
            ShotReceived?.Invoke(shot, ship, shot.Tick);
        if (_stagedShotCount == ShotStagingCapacity) { ShotStagingDrops++; return; }
        _stagedShots[_stagedShotCount++] = shot;
        ShotStagingHighWater = Math.Max(ShotStagingHighWater, _stagedShotCount);
    }

    public void PublishShots()
    {
        if (!IsHost()) return;
        var recipients = _joins.Snapshot();
        var hasRecipient = false;
        foreach (var (_, join) in recipients)
            if (join.Phase == PeerJoinPhase.Ready) { hasRecipient = true; break; }
        if (!hasRecipient) { _stagedShotCount = _stagedProjectileCount = 0; return; }
        PublishAreas();
        PublishProjectiles();
        for (var offset = 0; offset < _stagedShotCount; offset += ShotEventCodec.MaxEvents)
        {
            var count = Math.Min(ShotEventCodec.MaxEvents, _stagedShotCount - offset);
            var bytes = _shotPacketBuffers[count - 1];
            ShotEventCodec.EncodeInto(_stagedShots.AsSpan(offset, count), bytes, ShotProfileCount);
            using Variant payloadValue = bytes;
            foreach (var (peer, join) in recipients)
                if (join.Phase == PeerJoinPhase.Ready && CanSendToPeer(peer))
                {
                    RpcId(peer, MethodName.ReceiveShots, (ReadOnlySpan<Variant>)[payloadValue]);
                    ShotBytesPublished += bytes.Length;
                }
        }
        _stagedShotCount = 0;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Unreliable, TransferChannel = NetworkChannels.Realtime)]
    private void ReceiveShots(byte[] bytes)
    {
        if (!IsHostMessage() || _clientJoin.Phase != ClientJoinPhase.Ready || SynchronizationCoordinator == null ||
            !ShotEventCodec.TryDecode(bytes, _decodedShots, ShotProfileCount, out var count)) return;
        var now = (long)SynchronizationCoordinator.HostEstimate;
        for (var i = 0; i < count; i++)
        {
            var shot = _decodedShots[i];
            if (!_shotSequences.Accept(shot.Session, shot.Item, shot.Sequence, shot.Tick, now)) continue;
            if (_pendingShotCount == PendingShotCapacity) { PendingShotDrops++; continue; }
            _pendingShots[_pendingShotCount++] = shot;
            PendingShotHighWater = Math.Max(PendingShotHighWater, _pendingShotCount);
        }
    }

    public void PresentShots(double localTick, double remoteTick)
    {
        _projectileQueue.Present(localTick, remoteTick, ProjectileReceived);
        for (var i = _pendingShotCount - 1; i >= 0; i--)
        {
            var shot = _pendingShots[i];
            ShipController? ship = null;
            if (!shot.IsTurret && ResolveNetworkEntity(shot.Entity) is { } entity) GameWorld.Entities.TryGetValue(entity, out ship);
            var timeline = ship?.LocallyControlled == true ? localTick : remoteTick;
            var expired = shot.Tick <= WeaponBaselineCutoff || timeline - shot.Tick > 30;
            if (!expired && timeline < shot.Tick) continue;
            _pendingShots[i] = _pendingShots[--_pendingShotCount];
            _pendingShots[_pendingShotCount] = default;
            if (expired) continue;
            // The host's world-space shot remains valid after its shooter leaves the topology.
            if (ship == null) ShotReceived?.Invoke(shot, null, timeline);
            else ship.ApplyAcceptedShotEvent(shot, timeline, ShotReceived);
        }
    }

    public void ClearShotPresentation(Guid session, long cutoff)
    {
        ClearToolPulses(session, cutoff);
        _stagedConsumableCount = 0;
        _stagedPurgeCount = 0;
        _consumableSequences.Clear(session, cutoff);
        _stagedProjectileCount = 0;
        _projectileQueue.Clear(session, cutoff);
        if (_shotSession != session) { _entityRegistry.Clear(); _hasEntityMap = false; }
        _shotSession = session; WeaponBaselineCutoff = cutoff;
        _pendingShotCount = 0; _stagedShotCount = 0;
        Array.Clear(_pendingShots); Array.Clear(_stagedShots);
        _shotSequences.Clear(session, cutoff);
        ShotPresentationCleared?.Invoke(cutoff);
    }

    private void ClearWeapons()
    {
        ClearShotPresentation(Guid.Empty, -1);
        _publishedAreaRevision = 0;
        _receivedAreaTick = -1;
        Array.Clear(_decodedAreas);
        Array.Clear(_decodedOrbs);
        ClearWeaponStates();
        ShotReceived = null; ShotPresentationCleared = null;
        ProjectileReceived = null; VisitProjectiles = null;
        ToolPulseReceived = null;
        ConsumableUseReceived = null;
    }
}
