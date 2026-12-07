using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.UtilitySystem;
namespace sMPGWM.Scripts.NetworkSystem;

public partial class HeartbeatMonitor : AbstractSingleton<HeartbeatMonitor>
{
    private static readonly ContextLogger Log = new(nameof(HeartbeatMonitor));
    public event Action<string>? Failed;
    public event Action<int, string>? PeerTimedOut;
    [Export] public double RequestIntervalSeconds { get; set; } = 5;
    [Export] public double SilenceTimeoutSeconds { get; set; } = 20;
    private sealed class Peer
    {
        public double Seen, Next;
        public readonly Dictionary<long, double> Pending = new(64);
    }
    private readonly Dictionary<int, Peer> _peers = new(MovementSystem.MovementWire.MaxPlayers);
    private int[] _peerIds = new int[MovementSystem.MovementWire.MaxPlayers];
    private readonly long[] _expiredSequences = new long[64];
    private bool _host, _running, _active;
    private double _seen;
    private long _sequence, _received;
    private static double Now => Time.GetTicksMsec() / 1000.0;
    public void Initialize(bool host)
    {
        Stop();
        _host = host;
        _running = true;
        ProcessMode = ProcessModeEnum.Always;
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Heartbeat monitoring started: host={host} intervalSeconds={RequestIntervalSeconds} timeoutSeconds={SilenceTimeoutSeconds}.");
    }
    public void Track(int id)
    {
        if (!_running || !_host || id <= 1 || _peers.ContainsKey(id)) return;
        _peers.Add(id, new Peer { Seen = Now, Next = Now + Math.Max(.1, RequestIntervalSeconds) });
        if (_peerIds.Length < _peers.Count) Array.Resize(ref _peerIds, _peers.Count);
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Heartbeat peer tracked: peer={id}.");
    }
    public void ActivateClient() { if (_running && !_host && !_active) { _active = true; _seen = Now; } }
    public void Remove(int id) => _peers.Remove(id);
    public void Stop() { _running = _active = false; _peers.Clear(); _sequence = _received = 0; }
    public override void _Process(double delta)
    {
        if (!_running) return;
        var now = Now;
        var timeout = Math.Max(.1, SilenceTimeoutSeconds);
        if (!_host)
        {
            if (_active && now - _seen >= timeout)
            {
                Stop();
                Log.Warning("Host heartbeat timed out; ending session.");
                Failed?.Invoke("Host stopped responding");
            }
            return;
        }
        var peerCount = 0;
        foreach (var id in _peers.Keys) _peerIds[peerCount++] = id;
        for (var i = 0; i < peerCount; i++)
        {
            var id = _peerIds[i];
            if (!_peers.TryGetValue(id, out var peer)) continue;
            if (now - peer.Seen >= timeout)
            {
                _peers.Remove(id);
                if (Log.IsEnabled(LogLevel.Warning)) Log.Warning($"Peer heartbeat timed out: peer={id}");
                PeerTimedOut?.Invoke(id, "Heartbeat timeout");
                continue;
            }
            var expiredCount = 0;
            foreach (var (pendingSequence, expiry) in peer.Pending)
                if (now >= expiry) _expiredSequences[expiredCount++] = pendingSequence;
            for (var j = 0; j < expiredCount; j++) peer.Pending.Remove(_expiredSequences[j]);
            if (now < peer.Next) continue;
            peer.Next = now + Math.Max(.1, RequestIntervalSeconds);
            if (peer.Pending.Count >= 64) continue;
            var sequence = ++_sequence;
            peer.Pending.Add(sequence, now + timeout);
            var result = RpcId(id, MethodName.HeartbeatRequest, (ReadOnlySpan<Variant>)[sequence]);
            if (Log.IsEnabled(LogLevel.Trace))
                Log.Trace($"Heartbeat sent: peer={id} sequence={sequence} result={result}");
        }
    }
    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = NetworkChannels.Control)]
    private void HeartbeatRequest(long sequence)
    {
        if (!_running || _host || !_active || Multiplayer.GetRemoteSenderId() != 1 || sequence <= _received) return;
        _received = sequence;
        _seen = Now;
        var result = RpcId(1, MethodName.HeartbeatResponse, (ReadOnlySpan<Variant>)[sequence]);
        if (Log.IsEnabled(LogLevel.Trace))
            Log.Trace($"Heartbeat response sent: host=1 sequence={sequence} result={result}");
    }
    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = NetworkChannels.Control)]
    private void HeartbeatResponse(long sequence)
    {
        var id = Multiplayer.GetRemoteSenderId();
        if (!_running || !_host || !_peers.TryGetValue(id, out var peer) ||
            !peer.Pending.Remove(sequence, out var expires) || Now >= expires) return;
        peer.Seen = Now;
        if (Log.IsEnabled(LogLevel.Trace))
            Log.Trace($"Heartbeat response accepted: peer={id} sequence={sequence}");
    }
    protected override void OnExitTree() => Stop();
}
