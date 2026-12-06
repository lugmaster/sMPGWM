using System;
using System.Collections.Generic;
using Godot;
using GodotAdvancedLogger.addons.godot_advanced_logger.core;

namespace sMPGWM.Scripts.NetworkSystem.NetworkInternal;

public abstract partial class BaseNetwork : Node
{
    private static readonly ContextLogger Log = new(nameof(BaseNetwork));
    public virtual ulong VerifiedSteamIdentity(int peer) => 0;
    public event Action? TransportReady;
    public event Action<string>? Failed;
    public NetworkStartupData NetworkStartupData { get; init; } = null!;
    protected MultiplayerPeer? Peer;
    protected bool Stopped { get; private set; }
    protected bool Starting => !Stopped && _deadline != 0;
    private bool _started;
    private ulong _deadline;
    private readonly List<Action> _disconnectSignals = new();

    protected void Subscribe(Action connect, Action disconnect)
    {
        connect();
        _disconnectSignals.Add(disconnect);
    }

    public void Start()
    {
        if (_started || Stopped) return;
        _started = true;
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Transport starting: type={NetworkStartupData.Type} role={NetworkStartupData.Role} capacity={NetworkStartupData.MaxPlayers} timeoutMs={NetworkStartupData.ConnectionTimeoutMs}.");
        _deadline = Time.GetTicksMsec() + (ulong)Math.Max(1, NetworkStartupData.ConnectionTimeoutMs);
        if (NetworkStartupData.MaxPlayers is < 1 or > 10)
        {
            FailTransport("Hosting requires 1-10 player capacity.");
            return;
        }
        StartTransport();
    }

    protected abstract void StartTransport();

    protected void ReadyTransport()
    {
        if (!Starting) return;
        _deadline = 0;
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Transport connected: type={NetworkStartupData.Type} role={NetworkStartupData.Role}.");
        TransportReady?.Invoke();
    }

    protected void FailTransport(string reason)
    {
        if (Stopped) return;
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Transport ended: type={NetworkStartupData.Type} reason={reason}");
        Failed?.Invoke(reason);
        Cleanup();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (Starting && Time.GetTicksMsec() >= _deadline) FailTransport("Connection timed out.");
    }

    public void Cleanup()
    {
        if (Stopped) return;
        Stopped = true;
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Releasing transport resources: type={NetworkStartupData.Type}.");
        SetPhysicsProcess(false);
        TransportReady = null;
        Failed = null;
        foreach (var disconnect in _disconnectSignals) disconnect();
        _disconnectSignals.Clear();
        try { ReleaseResources(); }
        finally
        {
            if (Peer != null)
            {
                if (Multiplayer.MultiplayerPeer == Peer) Multiplayer.MultiplayerPeer = null;
                Peer.Close();
                Peer.Dispose();
                Peer = null;
            }
        }
    }

    protected virtual void ReleaseResources() { }
    public override void _ExitTree() => Cleanup();
}
