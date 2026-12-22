using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.AbilitySystem;
using System;
using System.Collections.Generic;
using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using Godot;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.WorldSystem;
using GameWorld = sMPGWM.Scripts.WorldSystem.GameWorld;
using PlayerController = sMPGWM.Scripts.PlayerControllerSystem.PlayerController;

namespace sMPGWM.Scripts.NetworkSystem;

/// <summary>Orders input, fixed movement and completed-step publication; delegates client algorithms.</summary>
public partial class SynchronizationCoordinator : Node
{
    private static readonly ContextLogger Log = new(nameof(SynchronizationCoordinator));
    public PlayerController PlayerController { get; init; } = null!;
    public GameWorld GameWorld { get; init; } = null!;
    public NetworkManager NetworkManager { get; set; } = null!;
    private Guid _session;
    public Guid Session
    {
        get => _session;
        private set
        {
            if (_session == value) return;
            _session = value;
            SessionWireIdentity = value.ToString("N");
        }
    }
    public string SessionWireIdentity { get; private set; } = Guid.Empty.ToString("N");
    public long CompletedTick { get; private set; }
    public long PredictionTick => _prediction.Tick;
    public int Lead => _clock.Lead;
    public double HostEstimate => _clock.HostEstimate;
    public double PresentationTick => NetworkManager.IsHost() ? CompletedTick : _clock.PresentationTick;
    internal (double Local, double Remote) EffectPresentationTicks
    {
        get
        {
            if (!NetworkManager.IsHost()) return (_clock.HostEstimate, _clock.PresentationTick);
            var tick = CompletedTick + Engine.GetPhysicsInterpolationFraction();
            return (tick, tick);
        }
    }
    private bool _active;
    private Func<int, bool>? _gameplayReady;
    private Action<int, long, AbilityActivationResult>? _abilityCompleted;
    private readonly NetworkClock _clock = new(Time.GetTicksMsec);
    private readonly ClientSynchronizationState _client = new(Time.GetTicksMsec);
    private readonly LocalMovementPrediction _prediction = new();
    private readonly RemoteMovementPresentation _remote = new();
    private readonly Dictionary<int, CommandQueue> _queues = new(MovementWire.MaxPlayers);
    private readonly Dictionary<int, (string, long)> _bindings = new(MovementWire.MaxPlayers);
    private readonly Dictionary<int, PacketRateLimiter> _traffic = new(MovementWire.MaxPlayers);
    private readonly List<MovementSample> _snapshotSamples = new(WorldTopology.MaxEntities);
    private readonly List<int> _departedPeers = new(MovementWire.MaxPlayers);
    private readonly List<MovementSample> _receivedSamples = new(WorldTopology.MaxEntities);
    private readonly MovementCommand[] _receivedCommands = new MovementCommand[MovementWire.MaxCommands];
    private readonly MovementCommand[] _recentCommands = new MovementCommand[MovementWire.MaxCommands];
    private readonly byte[][] _snapshotBuffers = CreateBuffers(WorldTopology.MaxEntities + 1, MovementWire.SnapshotHeaderBytes, MovementWire.SampleBytes);
    private readonly byte[][] _commandBuffers = CreateBuffers(MovementWire.MaxCommands + 1, MovementWire.CommandHeaderBytes, MovementWire.CommandBytes);
    private readonly byte[][] _baselineBuffers = CreateBuffers(WorldTopology.MaxEntities + 1, MovementWire.SnapshotHeaderBytes, MovementWire.BaselineSampleBytes);
    private readonly byte[][] _configurationBuffers = CreateBuffers(WorldTopology.MaxEntities + 1, MovementConfigurationWire.HeaderBytes, MovementConfigurationWire.StateBytes);
    private readonly MovementConfigurationCache _configurations = new();
    private readonly List<MovementSample> _changedConfigurations = new(WorldTopology.MaxEntities);
    private readonly MovementConfigurationState[] _receivedConfigurations = new MovementConfigurationState[WorldTopology.MaxEntities];
    private long _configurationTopologyRevision = -1;
    private Func<string, bool>? _entityExists;
    private Func<string, int>? _entityIndex;
    private Func<int, string?>? _resolveEntity;
    private Action<PlayerSession, MovementSample>? _applyRemote;
    private Action<PlayerSession, MovementSample>? _applyLocal;
    private long _receiveTick;
    private bool _receiveBaseline, _receiveReconcile;

    internal static byte[][] CreateBuffers(int count, int header, int row)
    {
        var buffers = new byte[count][];
        for (var i = 0; i < count; i++) buffers[i] = new byte[header + i * row];
        return buffers;
    }


    public void Activate()
    {
        if (Engine.PhysicsTicksPerSecond != SimulationTiming.StepsPerSecond) { Log.Error("Synchronization requires 60 Hz physics."); NetworkManager.FailSession("Synchronization requires 60 Hz physics."); return; }
        if (NetworkManager.IsHost())
        {
            Session = Guid.NewGuid();
            CompletedTick = GameWorld.InitialCompletedTick;
            NetworkManager.ClearShotPresentation(Session, CompletedTick);
            foreach (var ship in GameWorld.Ships) NetworkManager.GetNetworkEntityIndex(ship.EntityId);
            if (GameWorld.IsRestored) NetworkManager.VisitProjectiles?.Invoke(NetworkManager.StageProjectile);
        }
        else if (!_client.HasBaseline) { Log.Error("Missing movement baseline."); NetworkManager.FailSession("Missing movement baseline."); return; }
        PlayerController.UsePredictionCamera(!NetworkManager.IsHost());
        if (NetworkManager.IsHost())
            foreach (var owner in GameWorld.Participants)
                if (owner.ControlledShip != null) Queue(owner.ControllingPeerId, owner);
        _active = true; _client.Activate();
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Synchronization activated: host={NetworkManager.IsHost()} session={SessionWireIdentity} tick={CompletedTick}.");
    }

    public byte[] Baseline()
    {
        CaptureMovement();
        var bytes = _baselineBuffers[_snapshotSamples.Count];
        MovementWire.BaselineInto(Session, CompletedTick, _snapshotSamples, _entityIndex ??= NetworkManager.GetNetworkEntityIndex, bytes);
        return bytes;
    }

    private void CaptureMovement()
    {
        _snapshotSamples.Clear();
        foreach (var owner in GameWorld.Participants)
            if (owner.ControlledShip != null)
            {
                if (NetworkManager.IsHost()) Queue(owner.ControllingPeerId, owner);
                _snapshotSamples.Add(MovementStateAdapter.Capture(owner.ControllingPeerId, owner,
                    _queues.TryGetValue(owner.ControllingPeerId, out var queue) ? queue.LatestArrival : CompletedTick));
            }
        foreach (var ship in GameWorld.Ships)
            if (ship.ControllingPlayer == null)
                _snapshotSamples.Add(ship.CaptureMovementSyncState(0, 0, CompletedTick));
    }

    private byte[] Snapshot()
    {
        CaptureMovement();
        PruneConfigurations();
        _changedConfigurations.Clear();
        foreach (var sample in _snapshotSamples)
            if (!_configurations.TryResolve(sample.Entity, sample.ConfigurationRevision, out _))
                _changedConfigurations.Add(sample);
        if (_changedConfigurations.Count > 0)
        {
            var changes = _configurationBuffers[_changedConfigurations.Count];
            MovementConfigurationWire.EncodeInto(Session, _changedConfigurations, _entityIndex ??= NetworkManager.GetNetworkEntityIndex, changes);
            NetworkManager.PublishMovementConfigurations(changes);
            foreach (var sample in _changedConfigurations)
                _configurations.Remember(new(sample.Entity, sample.ConfigurationRevision, sample.Configuration));
        }
        var bytes = _snapshotBuffers[_snapshotSamples.Count];
        MovementWire.SnapshotInto(Session, CompletedTick, _snapshotSamples, _entityIndex ??= NetworkManager.GetNetworkEntityIndex, bytes);
        if (Log.IsEnabled(LogLevel.Trace)) Log.Trace($"Movement snapshot encoded: tick={CompletedTick} entities={_snapshotSamples.Count} bytes={bytes.Length}.");
        return bytes;
    }

    public void AcceptCommands(int peer, byte[] bytes)
    {
        if (!_active || !NetworkManager.IsHost() || !NetworkManager.MovementReady(peer)) return;
        ulong now = Time.GetTicksMsec();
        if (!_traffic.TryGetValue(peer, out var limiter)) _traffic.Add(peer, limiter = new());
        if (!limiter.TryAccept(now)) return;
        if (!MovementWire.ReadCommands(bytes, _receivedCommands, out var session, out var entity, out var generation, out var count) ||
            session != Session || !GameWorld.Players.TryGetValue(peer, out var owner) ||
            owner.ControlledShip == null || NetworkManager.GetNetworkEntityIndex(owner.ControlledShip.EntityId) != entity || owner.ControlGeneration != generation) return;
        var queue = Queue(peer, owner);
        for (var i = 0; i < count; i++) queue.Accept(_receivedCommands[i], CompletedTick);
        if (Log.IsEnabled(LogLevel.Trace)) Log.Trace($"Movement commands received: peer={peer} tick={CompletedTick} count={count}.");
    }

    private CommandQueue Queue(int peer, PlayerSession owner)
    {
        var binding = (owner.ControlledShip!.EntityId, owner.ControlGeneration);
        if (!_bindings.TryGetValue(peer, out var previous) || previous != binding)
        {
            _bindings[peer] = binding; _queues[peer] = new();
        }
        return _queues[peer];
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!_active) return;
        if (CompletedTick >= MovementWire.MaxTick || PredictionTick >= MovementWire.MaxTick - 2)
        { Log.Error("Movement tick range exhausted."); NetworkManager.FailSession("Movement tick range exhausted."); return; }
        _departedPeers.Clear();
        foreach (var peer in _queues.Keys)
            if (!GameWorld.Players.TryGetValue(peer, out var owner) || owner.ControlledShip == null)
                _departedPeers.Add(peer);
        foreach (var peer in _traffic.Keys)
            if (!_queues.ContainsKey(peer) && (!GameWorld.Players.TryGetValue(peer, out var owner) || owner.ControlledShip == null))
                _departedPeers.Add(peer);
        foreach (var peer in _departedPeers) { ResetCommands(peer); _traffic.Remove(peer); }
        if (NetworkManager.IsHost())
        {
            NetworkManager.PublishWorldTopology();
            PlayerController.SampleMovementInput(_entityIndex ??= NetworkManager.GetNetworkEntityIndex);
            long tick = CompletedTick + 1;
            foreach (var owner in GameWorld.Participants)
            {
                var peer = owner.ControllingPeerId;
                var ship = owner.ControlledShip; if (ship == null) continue;
                var q = Queue(peer, owner);
                if (peer == 1) q.Accept(new(tick, ship.ShipInputState), CompletedTick);
                ship.SetInput(q.Consume(tick));
            }
            NetworkManager.GameplaySimulation.Step(new SimulationStep(tick), _gameplayReady ??= NetworkManager.MovementReady,
                _abilityCompleted ??= NetworkManager.CompleteAbility);
            CompletedTick = tick;
            NetworkManager.PublishGameplay(tick);
            if (tick % SimulationTiming.StepsPerNetworkTick == 0)
            {
                NetworkManager.PublishMovement(Snapshot());
                NetworkManager.PublishShots();
                NetworkManager.PublishToolPulses();
            }
            return;
        }
        if (_client.NeedsRecovery()) Recover();
        if (_client.Recovering)
        {
            if (_client.TimedOut) { NetworkManager.FailSession("Movement recovery timed out."); return; }
            if (_client.RetryDue()) NetworkManager.RequestMovementBaseline(_client.Request);
            return;
        }
        if (_clock.TryProbe(out var token)) NetworkManager.SendTimingProbe(token);
        if (PlayerController.PlayerSession?.ControlledShip is { } preparingShip &&
            !GameWorld.AreAsteroidsReadyAt(preparingShip.Position)) return;
        var local = PlayerController.PlayerSession?.ControlledShip;
        if (local == null) { _client.FinishWarmup(); return; }
        if (_prediction.AtCapacity || Math.Abs(PredictionTick - HostEstimate) > 32) { Recover(); return; }
        long target = (long)Math.Floor(HostEstimate) + Lead;
        int steps = PredictionTick < target - 1 ? 2 : PredictionTick > target + 1 ? 0 : 1;
        // Keep short presses queued until there is a command to carry them.
        if (steps != 0) PlayerController.SampleMovementInput(_entityIndex ??= NetworkManager.GetNetworkEntityIndex);
        for (int n = 0; n < steps; n++)
        {
            _prediction.Step(Multiplayer.GetUniqueId(), PlayerController.PlayerSession!);
            if (PredictionTick % SimulationTiming.StepsPerNetworkTick == 0)
            {
                var count = _prediction.CopyRecentCommands(_recentCommands);
                var entity = NetworkManager.GetNetworkEntityIndex(local.EntityId);
                if (count == 0 || entity == 0) continue;
                var bytes = _commandBuffers[count];
                MovementWire.CommandsInto(Session, entity, PlayerController.PlayerSession!.ControlGeneration, _recentCommands.AsSpan(0, count), bytes);
                NetworkManager.SendMovementCommands(bytes);
            }
        }
        if (PredictionTick >= Math.Floor(HostEstimate) + Lead) _client.FinishWarmup();
    }

    public void TimingReply(long token, long hostTick)
    {
        if (_active && !_clock.Reply(token, hostTick)) Recover();
    }

    public bool Receive(byte[] bytes, bool baseline = false, long request = 0)
    {
        var samples = _receivedSamples;
        _resolveEntity ??= NetworkManager.ResolveNetworkEntity;
        Guid session;
        long tick;
        var decoded = baseline
            ? MovementWire.ReadBaseline(bytes, _resolveEntity, samples, out session, out tick)
            : MovementWire.ReadSnapshot(bytes, _resolveEntity, _configurations, samples, out session, out tick);
        if (!decoded) return false;
        foreach (var sample in samples)
            if (GameWorld.Players.TryGetValue(sample.Peer, out var owner) && owner.ControlledShip is { } ship &&
                ship.EntityId == sample.Entity && owner.ControlGeneration == sample.Generation &&
                (sample.ConfigurationRevision < ship.MovementConfigurationRevision ||
                 sample.ConfigurationRevision == ship.MovementConfigurationRevision && (sample.Configuration != ship.MovementConfiguration || sample.MovementEnabled != ship.MovementEnabled)))
                return false;
        if (baseline)
        {
            if (!_client.AcceptsBaseline(session, request)) return false;
            var expected = GameWorld.Entities.Count;
            if (samples.Count != expected) return false;
            foreach (var sample in samples)
                if (sample.Peer == 0)
                {
                    if (!GameWorld.Entities.TryGetValue(sample.Entity, out var entity) || entity.ControllingPlayer != null || sample.Generation != 0) return false;
                }
                else if (!GameWorld.Players.TryGetValue(sample.Peer, out var owner) || owner.ControlledShip?.EntityId != sample.Entity ||
                    owner.ControlGeneration != sample.Generation) return false;
            Session = session;
            _configurations.Clear();
            foreach (var sample in samples)
                _configurations.Remember(new(sample.Entity, sample.ConfigurationRevision, sample.Configuration));
            NetworkManager.ClearShotPresentation(session, tick);
            PlayerController.ResetFireInput();
            _client.ApplyBaseline(session, tick);
            _prediction.Reset(tick); _remote.Reset(tick); _clock.ClearProbes();
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Movement baseline applied: session={SessionWireIdentity} request={request} tick={tick} entities={samples.Count}.");
        }
        else if (!_client.ObserveSnapshot(session, tick)) return false;
        CompletedTick = tick;
        _clock.Observe(tick, baseline);
        // Warm-up snapshots refresh liveness and remote proxies but cannot reconcile an unfinished history.
        bool reconcile = baseline || _client.Phase == ClientSynchronizationPhase.Predicting;
        _receiveTick = tick; _receiveBaseline = baseline; _receiveReconcile = reconcile;
        foreach (var sample in samples)
            if (sample.Peer == 0 && sample.Generation == 0 && GameWorld.Entities.TryGetValue(sample.Entity, out var ship) && ship.ControllingPlayer == null)
                _remote.Apply(NetworkManager.GetNetworkEntityIndex(sample.Entity), ship, tick, sample, baseline);
        MovementSnapshotApplication.Apply(samples, GameWorld.Players,
            _applyRemote ??= ApplyRemoteSample, _applyLocal ??= ApplyLocalSample);
        if (Log.IsEnabled(LogLevel.Trace)) Log.Trace($"Movement snapshot applied: tick={tick} entities={samples.Count} reconcile={reconcile}.");
        return true;
    }

    private void PruneConfigurations()
    {
        if (_configurationTopologyRevision == GameWorld.TopologyRevision) return;
        _configurations.Prune(_entityExists ??= GameWorld.Entities.ContainsKey);
        _configurationTopologyRevision = GameWorld.TopologyRevision;
    }

    public bool ReceiveConfigurations(byte[] bytes)
    {
        if (!MovementConfigurationWire.TryDecode(bytes, _resolveEntity ??= NetworkManager.ResolveNetworkEntity,
                _receivedConfigurations, out var session, out var count) || session != Session) return false;
        PruneConfigurations();
        for (var i = 0; i < count; i++)
            if (!_configurations.Remember(_receivedConfigurations[i])) return false;
        return true;
    }

    private void ApplyRemoteSample(PlayerSession owner, MovementSample sample) =>
        _remote.Apply(NetworkManager.GetNetworkEntityIndex(sample.Entity), owner.ControlledShip!, _receiveTick, sample, _receiveBaseline);

    private void ApplyLocalSample(PlayerSession owner, MovementSample sample)
    {
        if (_receiveBaseline || !_active || sample.ConfigurationRevision != owner.ControlledShip!.MovementConfigurationRevision)
        {
            _prediction.ApplyBaseline(_receiveTick, sample, owner.ControlledShip!);
            _client.RestartWarmup();
        }
        else if (_receiveReconcile && !_prediction.Reconcile(sample.Peer, owner, _receiveTick, sample)) Recover();
    }

    public override void _Process(double delta)
    {
        if (!_active) return;
        var client = !NetworkManager.IsHost();
        var presentationTick = client ? _clock.PresentationTick : 0;
        if (client)
        {
            if (!_client.CanPresent) return;
            NetworkManager.PresentShots(_clock.HostEstimate, presentationTick);
            _remote.RenderEntities(delta, presentationTick, GameWorld.Entities);
            PlayerController.PlayerSession?.ControlledShip?.ShipPresentation.RenderLocal(delta);
        }
        GameWorld.StationPool?.AimTurrets(GameWorld);
        foreach (var ship in GameWorld.Ships)
        {
            if (client) ship.ShipPresentation.AdvanceShieldContacts(presentationTick);
            ship.ShipPresentation.UpdateEngine(delta);
            if (ship.ShipRuntime is { Turrets: not null, WeaponsAvailable: true, IsOnStandby: false })
                ship.ShipPresentation.Turrets?.Aim(GameWorld, ship.ShipRuntime.FactionId);
        }
    }

    private void Recover()
    {
        if (!_client.BeginRecovery()) return;
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Movement recovery started: request={_client.Request} completed={CompletedTick} predicted={PredictionTick} hostEstimate={HostEstimate}.");
        _prediction.Reset(PredictionTick); _remote.Reset(CompletedTick); _clock.ClearProbes();
        PlayerController.PlayerSession?.ControlledShip?.ClearInput();
        PlayerController.ResetFireInput();
        NetworkManager.ClearShotPresentation(Session, CompletedTick);
        NetworkManager.RequestMovementBaseline(_client.Request);
    }
    public void BindingChanged(int peer)
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Movement binding changed: peer={peer} tick={CompletedTick}.");
        NetworkManager.GameplaySimulation.RemovePeer(peer);
        ResetCommands(peer);
        if (peer == Multiplayer.GetUniqueId())
        {
            _prediction.Reset(CompletedTick);
            PlayerController.PlayerSession?.ControlledShip?.ShipPresentation.Snap();
            if (_active) Recover();
        }
    }
    public void ResetCommands(int peer)
    {
        _queues.Remove(peer); _bindings.Remove(peer);
        // Movement recovery must not discard reliable weapon settings awaiting the next physics step.
        if (GameWorld.Players.TryGetValue(peer, out var owner)) owner.ControlledShip?.ClearInput();
    }
    public void ResetCommandsForRecovery(int peer)
    {
        ResetCommands(peer);
        if (!GameWorld.Players.TryGetValue(peer, out var owner) || owner.ControlledShip is not { } ship) return;
        _bindings[peer] = (ship.EntityId, owner.ControlGeneration);
        // Previously issued commands may still be in flight anywhere inside the 32-tick admission window.
        _queues[peer] = new CommandQueue(CompletedTick + 32);
    }
    public void Stop()
    {
        if (_active) Log.Debug("Synchronization stopped; prediction and command queues cleared.");
        _active = false; ProcessMode = ProcessModeEnum.Disabled; _client.Stop();
        _queues.Clear(); _bindings.Clear(); _traffic.Clear(); _configurations.Clear();
        _prediction.Reset(PredictionTick); _remote.Reset(CompletedTick); _clock.ClearProbes();
    }
    public override void _ExitTree() => Stop();
}
