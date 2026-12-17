using System;
using Godot;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private readonly ProjectileEvent[] _stagedProjectiles = new ProjectileEvent[ProjectilePool.Capacity * 2];
    private readonly ProjectileEvent[] _decodedProjectiles = new ProjectileEvent[ProjectileEventCodec.MaxTerminals];
    private readonly ProjectileEventQueue _projectileQueue = new();
    private readonly byte[][] _flightPackets = CreateProjectilePackets(ProjectileEventCodec.MaxFlights, ProjectileEventCodec.FlightBytes);
    private readonly byte[][] _terminalPackets = CreateProjectilePackets(ProjectileEventCodec.MaxTerminals, ProjectileEventCodec.TerminalBytes);
    private int _stagedProjectileCount;
    public Action<Action<ProjectileEvent>>? VisitProjectiles { get; set; }
    public event Action<ProjectileEvent, ShipController?, double>? ProjectileReceived;
    public long ProjectileBytesPublished { get; private set; }
    public int ProjectileStagingHighWater { get; private set; }
    public int PendingProjectileHighWater => _projectileQueue.HighWater;
    public long PendingProjectileDrops => _projectileQueue.Drops;

    private static byte[][] CreateProjectilePackets(int capacity, int stride)
    {
        var packets = new byte[capacity + 1][];
        for (var i = 0; i <= capacity; i++)
            packets[i] = new byte[ProjectileEventCodec.HeaderBytes + i * stride];
        return packets;
    }

    private ShipController? ProjectileShooter(in ProjectileEvent value) =>
        ResolveNetworkEntity(value.Entity) is { } entity && GameWorld.Entities.TryGetValue(entity, out var ship) &&
        (ship.ControllingPlayer?.ControlGeneration ?? 0) == value.Generation ? ship : null;

    public void StageProjectile(ProjectileEvent value)
    {
        if (!IsHost() || SynchronizationCoordinator == null || value.Session != SynchronizationCoordinator.Session ||
            !ProjectileEventCodec.IsValid(value, ShotProfileCount)) return;
        var baseline = value.Kind == ProjectileEventKind.Baseline;
        ProjectileReceived?.Invoke(value, ProjectileShooter(value), baseline ? SynchronizationCoordinator.CompletedTick : value.Tick);
        if (baseline) return;
        if (_stagedProjectileCount == _stagedProjectiles.Length) PublishProjectiles();
        _stagedProjectiles[_stagedProjectileCount++] = value;
        ProjectileStagingHighWater = Math.Max(ProjectileStagingHighWater, _stagedProjectileCount);
    }

    private void PublishProjectiles()
    {
        if (_stagedProjectileCount == 0) return;
        var recipients = _joins.Snapshot();
        for (var offset = 0; offset < _stagedProjectileCount;)
        {
            var flight = ProjectileEventCodec.IsFlight(_stagedProjectiles[offset].Kind);
            var packets = flight ? _flightPackets : _terminalPackets;
            var count = 1;
            while (count < packets.Length - 1 && offset + count < _stagedProjectileCount &&
                ProjectileEventCodec.IsFlight(_stagedProjectiles[offset + count].Kind) == flight) count++;
            var bytes = packets[count];
            ProjectileEventCodec.EncodeInto(_shotSession, ProjectileEventCodec.Live,
                _stagedProjectiles.AsSpan(offset, count), bytes, ShotProfileCount);
            using Variant payload = bytes;
            foreach (var (peer, join) in recipients)
                if (join.Phase == PeerJoinPhase.Ready && CanSendToPeer(peer) &&
                    RpcId(peer, MethodName.ReceiveProjectiles, (ReadOnlySpan<Variant>)[payload]) == Error.Ok)
                    ProjectileBytesPublished += bytes.Length;
            offset += count;
        }
        _stagedProjectileCount = 0;
    }

    private bool SendProjectileBaseline(int peer)
    {
        // Ordered with the movement baseline and live events. Even an empty snapshot advances the cutoff.
        var cutoff = SynchronizationCoordinator!.CompletedTick;
        var count = 0;
        var sent = false;
        var success = true;
        void Flush()
        {
            var bytes = _flightPackets[count];
            ProjectileEventCodec.EncodeInto(_shotSession, cutoff, _decodedProjectiles.AsSpan(0, count), bytes, ShotProfileCount);
            using Variant payload = bytes;
            success = RpcId(peer, MethodName.ReceiveProjectiles, (ReadOnlySpan<Variant>)[payload]) == Error.Ok;
            if (success) ProjectileBytesPublished += bytes.Length;
            sent = true;
            count = 0;
        }
        VisitProjectiles?.Invoke(value =>
        {
            if (!success) return;
            _decodedProjectiles[count++] = value;
            if (count == ProjectileEventCodec.MaxFlights) Flush();
        });
        if (!sent || count > 0) Flush();
        return success && RpcId(peer, MethodName.ReceiveAreas, AreaSnapshot()) == Error.Ok;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveProjectiles(byte[] bytes)
    {
        if (!IsHostMessage() || SynchronizationCoordinator == null ||
            !ProjectileEventCodec.TryDecode(bytes, _decodedProjectiles, ShotProfileCount, out var session, out var cutoff, out var count) ||
            session != SynchronizationCoordinator.Session) return;
        if (cutoff != ProjectileEventCodec.Live)
        {
            var joining = _clientJoin.Phase == ClientJoinPhase.AwaitingCompletion;
            var recovering = _clientJoin.Phase == ClientJoinPhase.Ready && cutoff == WeaponBaselineCutoff;
            // A flight can start between the initial movement snapshot and join completion.
            if (joining && cutoff > WeaponBaselineCutoff) ClearShotPresentation(session, cutoff);
            if (!(joining || recovering) || !_projectileQueue.BeginBaseline(session, cutoff)) return;
        }
        else if (_clientJoin.Phase != ClientJoinPhase.Ready) return;
        var now = (long)SynchronizationCoordinator.HostEstimate;
        for (var i = 0; i < count; i++)
        {
            ref readonly var value = ref _decodedProjectiles[i];
            _projectileQueue.Enqueue(value, ProjectileShooter(value), now);
        }
    }
}
