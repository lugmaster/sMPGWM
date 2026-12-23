using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using sMPGWM.Scripts.GameplayDataSystem;
using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.NetworkSystem.NetworkInternal;
using sMPGWM.Scripts.UtilitySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
using GameWorld = sMPGWM.Scripts.WorldSystem.GameWorld;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager : AbstractSingleton<NetworkManager>
{
    private static readonly ContextLogger Log = new(nameof(NetworkManager));
    private BaseNetwork? _activeNetwork;
    private NetworkStartupData? _startup;
    private bool _stopped;
    private bool _previousObjectDecoding;
    private bool _configuredApi;
    private MultiplayerPeer? _previousPeer;
    private Callable _previousAuthCallback;
    private double _previousAuthTimeout;
    private byte[] _authPayload = Array.Empty<byte>();
    private HostJoinProtocol _joins = null!;
    private ClientJoinProtocol _clientJoin = null!;
    private HeartbeatMonitor? _heartbeat;
    public SynchronizationCoordinator? SynchronizationCoordinator { get; set; }
    public GameWorld GameWorld { get; init; } = null!;
    public NetworkStartupData NetworkStartupData { get; init; } = null!;
    public event Action<string>? Failed;
    public event Action? SessionReady;
    public event Action<string>? InitializationProgress;
    private readonly HashSet<string> _initializationSteps = new(StringComparer.Ordinal);
    private bool _initialJoinComplete;

    private void ReportInitialization(string step)
    {
        if (!_stopped && !_initialJoinComplete && _initializationSteps.Add(step)) InitializationProgress?.Invoke(step);
    }
    public event Action<int, bool, string>? MembershipChanged;
    public event Action<string>? LocalJoined;

    protected override void OnReady()
    {
        _startup = NetworkStartupData;
        _joins = new HostJoinProtocol(NetworkStartupData.ConnectionTimeoutMs);
        _clientJoin = new ClientJoinProtocol(NetworkStartupData.ConnectionTimeoutMs);
        GameWorld.EntitySpawned += PrepareGameplayReplication;
        GameWorld.StationPermissionExpired += OnStationPermissionExpired;
        GameWorld.StationCeaseFire += OnStationCeaseFire;
        GameWorld.LootCollected += OnLootCollected;
        GameWorld.AsteroidDroppedLoot += OnAsteroidDroppedLoot;
        foreach (var ship in GameWorld.Ships) PrepareGameplayReplication(ship);
        // The composition root explicitly starts networking after gameplay initialization.
    }

    public void CreateNetwork()
    {
        if (_activeNetwork != null || _stopped || _startup == null) return;
        if (!Enum.IsDefined(_startup.Role) || !Enum.IsDefined(_startup.Type))
        {
            Log.Error("Invalid network role or transport.");
            FailSession("Invalid network role or transport.");
            return;
        }
        try
        {
            ReportInitialization(_startup.Role == NetworkRole.Host
                ? "Network: starting host transport" : "Network: connecting to host transport");
            var api = (SceneMultiplayer)Multiplayer;
            _previousObjectDecoding = api.AllowObjectDecoding;
            _previousPeer = api.MultiplayerPeer;
            _previousAuthCallback = api.AuthCallback;
            _previousAuthTimeout = api.AuthTimeout;
            _configuredApi = true;
            _authPayload = Compatibility.Payload();
            api.AllowObjectDecoding = false;
            api.AuthTimeout = Math.Max(1, _startup.ConnectionTimeoutMs) / 1000.0;
            api.AuthCallback = Callable.From<long, byte[]>(ReceiveAuthentication);
            api.PeerAuthenticating += AuthenticatePeer;
            api.PeerAuthenticationFailed += AuthenticationFailed;
            api.PeerDisconnected += PeerLeft;
            api.PeerConnected += PeerJoined;
            _activeNetwork = _startup.Type == NetworkType.Lan
                ? new EnetNetwork { NetworkStartupData = _startup }
                : new SteamNetwork { NetworkStartupData = _startup };
            _activeNetwork.TransportReady += OnNetworkConnected;
            _activeNetwork.Failed += FailSession;
            AddChild(_activeNetwork);

            _heartbeat = new HeartbeatMonitor { Name = "HeartbeatMonitor" };
            _heartbeat.Failed += FailSession;
            _heartbeat.PeerTimedOut += DepartPeer;
            AddChild(_heartbeat);
            _heartbeat.Initialize(_startup.Role == NetworkRole.Host);
            _activeNetwork.Start();
        }
        catch (Exception e) { Log.Error("Network startup failed.", e); FailSession($"Network startup failed: {e.Message}"); }
    }

    private void AuthenticatePeer(long peer)
    {
        if (_stopped) return;
        var api = (SceneMultiplayer)Multiplayer;
        if (_startup!.Role == NetworkRole.Host &&
            api.GetPeers().Length + api.GetAuthenticatingPeers().Length >= _startup!.MaxPlayers)
        {
            api.DisconnectPeer(checked((int)peer));
            return;
        }
        if (_startup!.Role == NetworkRole.Client && peer == 1)
            ReportInitialization("Network: authenticating and checking content compatibility");
        var result = api.SendAuth(checked((int)peer), _authPayload);
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Authentication sent: peer={peer} result={result}");
        if (result != Error.Ok) api.DisconnectPeer(checked((int)peer));
    }

    private void ReceiveAuthentication(long peer, byte[] data)
    {
        if (_stopped) return;
        var api = (SceneMultiplayer)Multiplayer;
        if (!Compatibility.Accept(data) || (_startup!.Role == NetworkRole.Client && peer != 1))
        {
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Authentication rejected: peer={peer} bytes={data.Length}");
            api.DisconnectPeer(checked((int)peer));
            return;
        }
        var result = api.CompleteAuth(checked((int)peer));
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Authentication completed: peer={peer} result={result}");
        if (result != Error.Ok) api.DisconnectPeer(checked((int)peer));
    }

    private void AuthenticationFailed(long peer)
    {
        if (Log.IsEnabled(LogLevel.Warning)) Log.Warning($"Authentication failed: peer={peer}");
        if (!_stopped && _startup!.Role == NetworkRole.Client)
            FailSession("Native protocol preflight failed or timed out.");
    }

    private void OnNetworkConnected()
    {
        if (_stopped) return;
        try { GameWorld.BindLocalPeer(Multiplayer.GetUniqueId()); }
        catch (Exception error) { Log.Error("Local participant binding failed.", error); FailSession($"Local participant binding failed: {error.Message}"); return; }
        if (_startup!.Role == NetworkRole.Host)
        {
            Log.Debug("Host transport ready.");
            try
            {
                ReportInitialization("Player: preparing host account, ship and starting loadout");
                EnrollEconomyPlayer(1, []);
                if (!GameWorld.Players.ContainsKey(1)) GameWorld.ApproveSpawn(1, _startup.PlayerStartupData);
                ReportInitialization("Network: host player ready");
                _initialJoinComplete = true;
                Log.Info("Hosted session; local player ready.");
                SessionReady?.Invoke();
            }
            catch (Exception error) { Log.Error("Host spawning failed.", error); FailSession($"Host spawning failed: {error.Message}"); }
            return;
        }
        var token = Guid.NewGuid().ToString("N");
        if (!_clientJoin.Begin(token, Time.GetTicksMsec())) return;
        ReportInitialization("Network: waiting for host handshake");
        Log.Debug("Network Client: waiting for host reply");
        var result = RpcId(1, nameof(Hello), token);
        if (result != Error.Ok) FailSession($"Hello send failed: {result}");
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Hello(string token)
    {
        var sender = Multiplayer.GetRemoteSenderId();
        if (!IsHost() || !Guid.TryParseExact(token, "N", out _) ||
            Array.IndexOf(Multiplayer.GetPeers(), sender) < 0 ||
            !_joins.Advance(sender, PeerJoinPhase.Connected, PeerJoinPhase.Verified, Time.GetTicksMsec())) return;
        var result = RpcId(sender, nameof(HelloReply), token, GameWorld.EconomyWorldIdentity);
        if (result != Error.Ok)
        {
            if (Log.IsEnabled(LogLevel.Warning)) Log.Warning($"Hello reply failed for peer {sender}: {result}");
            ((SceneMultiplayer)Multiplayer).DisconnectPeer(sender);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void HelloReply(string token, string world)
    {
        if (!IsHostMessage() || !_clientJoin.AcceptHello(token, Time.GetTicksMsec())) return;
        if (!Guid.TryParseExact(world, "N", out var worldId) || worldId == Guid.Empty)
        { FailSession("Invalid account world identity."); return; }
        ReportInitialization("Player: requesting ship and initial world state");
        _economyWorld = world;
        byte[] credential = [];
        if (_startup!.Type == NetworkType.Lan)
        {
            try
            {
                var path = ProjectSettings.GlobalizePath(LanReconnectCredentials.UserPath);
                credential = LanReconnectCredentials.ForWorld(path, worldId);
            }
            catch (Exception error) when (error is System.IO.IOException or System.IO.InvalidDataException or
                UnauthorizedAccessException or FormatException)
            {
                FailSession($"Could not load or create the LAN client ID. Check {LanReconnectCredentials.UserPath}.");
                return;
            }
        }
        Log.Debug("Network Client: host round trip complete");
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Spawn requested: ship='{_startup!.PlayerStartupData.ShipId}'");
        if (RpcId(1, nameof(RequestSpawn), _startup.PlayerStartupData.ToVariant(), credential) != Error.Ok)
            FailSession("Spawn request failed.");
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestSpawn(Variant payload, byte[] credential)
    {
        var peer = Multiplayer.GetRemoteSenderId();
        if (!IsHost() || !_joins.Is(peer, PeerJoinPhase.Verified)) return;
        if (_joins.Expired(peer, Time.GetTicksMsec()))
        {
            RejectJoin(peer, "Player join timed out.");
            return;
        }
        if (!PlayerStartupData.TryFromVariant(payload, out var data) || !PlayerStartupData.IsPlayerShip(data.ShipId))
        {
            RejectJoin(peer, "Invalid player startup payload.");
            return;
        }
        try
        {
            try { EnrollEconomyPlayer(peer, credential); }
            catch (InvalidOperationException error) { RejectJoin(peer, error.Message); return; }
            GameWorld.ApproveSpawn(peer, data);
            using var snapshot = WorldTopologyCodec.Encode(GameWorld.CaptureTopology(), GetNetworkEntityIndex);
            if (!SendUniverse(peer)) { RejectJoin(peer, "Universe manifest send failed."); return; }
            using var entityMap = NetworkEntityMap();
            if (RpcId(peer, nameof(ReceiveNetworkEntityMap), SynchronizationCoordinator!.SessionWireIdentity, entityMap) != Error.Ok)
            { RejectJoin(peer, "Entity topology send failed."); return; }
            using var gameplay = GameplaySnapshot();
            if (RpcId(peer, nameof(ReceiveInitialSpawns), snapshot, SynchronizationCoordinator!.Baseline(), gameplay) != Error.Ok)
            {
                RejectJoin(peer, "Initial spawn send failed.");
                return;
            }
            if (!SendAsteroidDiscovery(peer, true) || !SendAsteroidBaseline(peer) || !SendItems(peer) || !SendWallet(peer)) return;
            if (!_joins.Advance(peer, PeerJoinPhase.Verified, PeerJoinPhase.Spawning, Time.GetTicksMsec()))
            {
                RejectJoin(peer, "Player join timed out.");
                return;
            }
            PublishNetworkEntityMap();
            foreach (var other in _joins.Snapshot())
                if (other.Key != peer && other.Value.ReceivesWorld)
                    if (RpcId(other.Key, nameof(ReceiveWorldTopology), SynchronizationCoordinator!.SessionWireIdentity, snapshot) != Error.Ok)
                        RejectJoin(other.Key, "Spawn announcement failed.");
        }
        catch (Exception e) { Log.Error($"Player spawn failed: peer={peer}.", e); RejectJoin(peer, $"Spawning failed: {e.Message}"); }
    }

    private bool IsHostMessage() => !_stopped && _startup?.Role == NetworkRole.Client &&
        Multiplayer.GetRemoteSenderId() == 1;

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveInitialSpawns(Godot.Collections.Array snapshot, byte[] movement, Godot.Collections.Array gameplay)
    {
        if (!IsHostMessage() || _clientJoin.Phase != ClientJoinPhase.AwaitingSnapshot || _clientJoin.Expired(Time.GetTicksMsec())) return;
        try
        {
            ReportInitialization("Network: applying initial ships, movement and gameplay state");
            if (!_universeReceived) { FailSession("Universe manifest must arrive before the initial world."); return; }
            if (!WorldTopologyCodec.TryRead(snapshot, ResolveNetworkEntity, out var topology))
                { FailSession("Invalid initial world topology."); return; }
            var localPeer = Multiplayer.GetUniqueId();
            var hasHost = false;
            string? localEntity = null;
            foreach (var participant in topology.Participants)
            {
                if (participant.Peer == 1) hasHost = true;
                if (participant.Peer == localPeer) localEntity = participant.Entity;
            }
            if (!hasHost) { FailSession("Invalid initial world topology."); return; }
            var hasLocalShip = false;
            foreach (var entity in topology.Entities)
            {
                if (entity.EntityId != localEntity) continue;
                hasLocalShip = entity.ShipId == _startup!.PlayerStartupData.ShipId;
                break;
            }
            if (!hasLocalShip) { FailSession("Missing local ship."); return; }
            GameWorld.ApplyTopology(topology);
            if (GameWorld.LocalParticipant?.ControlledShip == null)
                throw new InvalidOperationException("Local controls were not bound.");
            if (SynchronizationCoordinator == null || !SynchronizationCoordinator.Receive(movement, true))
                { FailSession("Invalid initial movement baseline."); return; }
            if (!ApplyGameplay(gameplay, true)) { FailSession("Invalid or incomplete gameplay baseline."); return; }
            if (!_clientJoin.ApplySnapshot(Time.GetTicksMsec()))
                { FailSession("Player spawning timed out."); return; }
        }
        catch (ArgumentException error) { FailSession("Rejected host state: " + error.Message); }
        catch (Exception e) { Log.Error("Applying initial spawns failed.", e); FailSession($"Applying initial spawns failed: {e.Message}"); }
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ConfirmSpawnReady(string session, int entity, long generation)
    {
        var peer = Multiplayer.GetRemoteSenderId();
        if (!IsHost() || !_joins.Is(peer, PeerJoinPhase.Spawning) || !_asteroidReadyPeers.Contains(peer) || SynchronizationCoordinator == null ||
            session != SynchronizationCoordinator.SessionWireIdentity || !GameWorld.Players.TryGetValue(peer, out var owner) ||
            owner.ControlledShip is not { } ship || entity <= 0 || ResolveNetworkEntity(entity) != ship.EntityId || generation != owner.ControlGeneration) return;
        var now = Time.GetTicksMsec();
        if (_joins.Expired(peer, now))
        {
            RejectJoin(peer, "Player join timed out.");
            return;
        }
        // A joining client may have received topology changes since its initial snapshot.
        PublishWorldResources();
        if (!_asteroidReadyPeers.Contains(peer)) return;
        using var topology = WorldTopologyCodec.Encode(GameWorld.CaptureTopology(), GetNetworkEntityIndex);
        using var entityMap = NetworkEntityMap();
        using var gameplay = GameplaySnapshot();
        if (RpcId(peer, nameof(ReceiveNetworkEntityMap), session, entityMap) != Error.Ok ||
            RpcId(peer, nameof(ReceiveWorldTopology), session, topology) != Error.Ok ||
            RpcId(peer, nameof(ReceiveGameplay), session, gameplay) != Error.Ok)
        {
            RejectJoin(peer, "Join completion state send failed.");
            return;
        }
        if (!SendWorldResourceBaseline(peer) || !SendItems(peer)) return;
        using var selection = AbilitySelectionCodec.Encode(ship.AbilitySelection.Entries);
        if (!PublishRemoteEquipment(peer) || !SendProjectileBaseline(peer) ||
            RpcId(peer, nameof(JoinComplete), GameConfig.LobbyName, session, entity, generation,
                SynchronizationCoordinator.CompletedTick, GameWorld.Projectiles.Count, GameWorld.AreaRevision, selection) != Error.Ok)
        {
            RejectJoin(peer, "Join completion send failed.");
            return;
        }
        if (!_joins.Advance(peer, PeerJoinPhase.Spawning, PeerJoinPhase.Ready, now))
        {
            RejectJoin(peer, "Player join timed out.");
            return;
        }
        _heartbeat!.Track(peer);
        MembershipChanged?.Invoke(peer, true, "");
        AnnounceMembership(peer, true, "");
        if (Log.IsEnabled(LogLevel.Info)) Log.Info($"Player joined: peer={peer}");
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void JoinComplete(string gameName, string session, int entity, long generation,
        long cutoff, int projectileCount, long areaRevision, Godot.Collections.Array selection)
    {
        if (!IsHostMessage() || _clientJoin.Phase != ClientJoinPhase.AwaitingCompletion ||
            SynchronizationCoordinator == null || session != SynchronizationCoordinator.SessionWireIdentity ||
            GameWorld.LocalParticipant is not { } owner || owner.ControlledShip is not { } ship ||
            entity <= 0 || ResolveNetworkEntity(entity) != ship.EntityId || generation != owner.ControlGeneration) return;
        if (cutoff != WeaponBaselineCutoff || projectileCount < 0 || projectileCount != _projectileQueue.BaselineCount ||
            cutoff != _receivedAreaTick || areaRevision != GameWorld.AreaRevision)
        {
            FailSession("Incomplete projectile or area snapshot.");
            return;
        }
        if (!_hasItemBaseline || !_hasEntityMap || !_hasAsteroidBaseline || !_hasResourceBaseline ||
            !_hasDockingBaseline || !_clientJoin.Complete(Time.GetTicksMsec())) return;
        if (!AbilitySelectionCodec.TryDecode(selection, out var entries))
        {
            FailSession("Invalid initial ability selection.");
            return;
        }
        ship.AbilitySelection.Replace(entries);
        ReportInitialization("Network: initial world synchronization complete");
        _initialJoinComplete = true;
        _heartbeat!.ActivateClient();
        Log.Info("Joined session; local player ready.");
        SessionReady?.Invoke();
        LocalJoined?.Invoke(gameName);
    }

    private void PeerJoined(long peer)
    {
        if (!IsHost()) return;
        _joins.Begin((int)peer, Time.GetTicksMsec());
    }

    private void RejectJoin(int peer, string reason)
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Join rejected: peer={peer}: {reason}");
        if (!_joins.Reject(peer, Time.GetTicksMsec())) return;
        _heartbeat?.Remove(peer);
        RemovePeerAsteroids(peer);
        _sentDiscoveryRevision.Remove(peer);
        RpcId(peer, nameof(JoinRejected), reason);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void JoinRejected(string reason)
    {
        if (IsHostMessage()) FailSession(reason);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_stopped) return;
        FlushAbilitySelection();
        MaintainScanner();
        var now = Time.GetTicksMsec();
        MaintainTradeRequest(now);
        MaintainCraftingRequest(now);
        if (_clientJoin.Expired(now))
            FailSession(_clientJoin.Phase == ClientJoinPhase.AwaitingHello ? "Host reply timed out." : "Player spawning timed out.");
        if (!IsHost()) return;
        foreach (var (peer, join) in _joins.Snapshot())
        {
            if (!join.Expired(now)) continue;
            if (join.Phase == PeerJoinPhase.Rejected) DepartPeer(peer, "Join rejected");
            else RejectJoin(peer, "Player join timed out.");
        }
    }

    private void PeerLeft(long peer)
    {
        if (_stopped) return;
        if (IsHost()) DepartPeer((int)peer, "Disconnected");
        else if (peer == 1) FailSession("Host disconnected");
    }

    private void DepartPeer(int peer, string reason)
    {
        // Remove the protocol entry first so synchronous disconnect callbacks are harmless.
        if (_stopped || !_joins.Remove(peer, out var wasReady)) return;
        _heartbeat?.Remove(peer);
        if (Array.IndexOf(Multiplayer.GetPeers(), peer) >= 0)
            ((SceneMultiplayer)Multiplayer).DisconnectPeer(peer);
        _abilityResults.Remove(peer);
        _stationCommands.Remove(peer);
        RemovePeerAsteroids(peer);
        _sentDiscoveryRevision.Remove(peer);
        _hostScans.Remove(peer);
        _simulation?.RemovePeer(peer);
        _baselineRequests.Remove(peer); _timingRequests.Remove(peer);
        _gameplayBaselineRequests.Remove(peer);
        RemovePlayerItems(peer);
        RemoveEconomyPeer(peer);
        RemoveCraftingPeer(peer);
        GameWorld.Despawn(peer);
        PublishWorldTopology();
        if (!wasReady) return;
        if (Log.IsEnabled(LogLevel.Info)) Log.Info($"Player left: peer={peer} reason={reason}");
        MembershipChanged?.Invoke(peer, false, reason);
        AnnounceMembership(peer, false, reason);
    }

    private void AnnounceMembership(int peer, bool joined, string reason)
    {
        foreach (var other in _joins.Snapshot())
            if (other.Key != peer && other.Value.Phase == PeerJoinPhase.Ready && CanSendToPeer(other.Key))
                RpcId(other.Key, nameof(ReceiveMembership), peer, joined, reason);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveMembership(int peer, bool joined, string reason)
    {
        if (IsHostMessage() && _clientJoin.Phase == ClientJoinPhase.Ready)
        {
            if (Log.IsEnabled(LogLevel.Info)) Log.Info($"Player membership changed: peer={peer} joined={joined} reason={reason}");
            MembershipChanged?.Invoke(peer, joined, reason);
        }
    }

    private long _publishedTopologyRevision = -1;
    public void PublishWorldTopology()
    {
        if (!IsHost()) return;
        if (_publishedTopologyRevision == GameWorld.TopologyRevision) return;
        PublishWorldResources();
        var topology = GameWorld.CaptureTopology();
        _publishedTopologyRevision = GameWorld.TopologyRevision;
        PruneGameplayDeltas();
        using var payload = WorldTopologyCodec.Encode(topology, GetNetworkEntityIndex);
        PublishNetworkEntityMap();
        using Variant payloadValue = payload;
        foreach (var (peer, join) in _joins.Snapshot())
            if (join.ReceivesWorld && CanSendToPeer(peer))
                RpcId(peer, MethodName.ReceiveWorldTopology, (ReadOnlySpan<Variant>)[SynchronizationCoordinator!.SessionWireIdentity, payloadValue]);
    }
    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveWorldTopology(string session, Godot.Collections.Array payload)
    {
        if (!IsHostMessage() || !_clientJoin.HasWorld || session != SynchronizationCoordinator!.SessionWireIdentity) return;
        try
        {
            if (!WorldTopologyCodec.TryRead(payload, ResolveNetworkEntity, out var topology)) { FailSession("Invalid world topology."); return; }
            if (_clientJoin.Phase != ClientJoinPhase.Ready && GameWorld.LocalParticipant is { } owner)
            {
                var unchanged = false;
                foreach (var binding in topology.Participants)
                    if (binding.Peer == Multiplayer.GetUniqueId() && binding.Generation == owner.ControlGeneration &&
                        binding.Entity == owner.ControlledShip?.EntityId) unchanged = true;
                if (!unchanged) { FailSession("Local control changed during initialization. Please rejoin."); return; }
            }
            foreach (int peer in GameWorld.ApplyTopology(topology)) SynchronizationCoordinator.BindingChanged(peer);
            PruneGameplayDeltas();
        }
        catch (ArgumentException error) { FailSession("Rejected host state: " + error.Message); }
        catch (Exception error) { Log.Error("Applying world topology failed.", error); FailSession($"Applying world topology failed: {error.Message}"); }
    }

    public bool MovementReady(int peer) =>
        (peer == 1 || _joins.Is(peer, PeerJoinPhase.Ready) && AreAsteroidFieldsReady(peer)) &&
        (!GameWorld.Players.TryGetValue(peer, out var player) || player.ControlledShip == null ||
            GameWorld.AreAsteroidsReadyAt(player.ControlledShip.Position));

    private bool CanSendToPeer(int peer) => Multiplayer.MultiplayerPeer is not ENetMultiplayerPeer enet ||
        enet.GetPeer(peer)?.GetState() == ENetPacketPeer.PeerState.Connected;

    public void PublishMovement(byte[] payload)
    {
        if (!IsHost()) return;
        Variant payloadValue = default;
        try
        {
            foreach (var (peer, join) in _joins.Snapshot())
            {
                if (!join.ReceivesWorld) continue;
                if (payloadValue.VariantType == Variant.Type.Nil) payloadValue = payload;
                RpcId(peer, MethodName.ReceiveMovement, (ReadOnlySpan<Variant>)[payloadValue]);
            }
        }
        finally { payloadValue.Dispose(); }
    }
    public void SendMovementCommands(byte[] payload)
    {
        if (!_stopped) RpcId(1, MethodName.ReceiveCommands, (ReadOnlySpan<Variant>)[payload]);
    }
    public void SendTimingProbe(long token)
    {
        if (!_stopped) RpcId(1, MethodName.TimingProbe, (ReadOnlySpan<Variant>)[token]);
    }
    public void RequestMovementBaseline(long request) => RpcId(1, nameof(RequestBaseline), SynchronizationCoordinator!.SessionWireIdentity, request);
    private readonly Dictionary<int, ulong> _baselineRequests = new();
    private readonly Dictionary<int, ulong> _timingRequests = new();

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Unreliable, TransferChannel = NetworkChannels.Realtime)]
    private void ReceiveCommands(byte[] payload)
    {
        if (IsHost()) SynchronizationCoordinator?.AcceptCommands(Multiplayer.GetRemoteSenderId(), payload);
    }
    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Unreliable, TransferChannel = NetworkChannels.Realtime)]
    private void ReceiveMovement(byte[] payload)
    {
        if (IsHostMessage() && _clientJoin.HasWorld) SynchronizationCoordinator?.Receive(payload);
    }
    private bool AllowRequest(Dictionary<int, ulong> requests, int peer, ulong interval)
    {
        ulong now = Time.GetTicksMsec();
        if (requests.TryGetValue(peer, out var last) && now - last < interval) return false;
        requests[peer] = now; return true;
    }
    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Unreliable, TransferChannel = NetworkChannels.Realtime)]
    private void TimingProbe(long token)
    {
        int peer = Multiplayer.GetRemoteSenderId();
        if (IsHost() && _joins.Is(peer, PeerJoinPhase.Ready) && AllowRequest(_timingRequests, peer, 500))
            RpcId(peer, MethodName.TimingResponse, (ReadOnlySpan<Variant>)[token, SynchronizationCoordinator!.CompletedTick]);
    }
    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Unreliable, TransferChannel = NetworkChannels.Realtime)]
    private void TimingResponse(long token, long tick)
    {
        if (IsHostMessage()) SynchronizationCoordinator?.TimingReply(token, tick);
    }
    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestBaseline(string session, long request)
    {
        int peer = Multiplayer.GetRemoteSenderId();
        if (IsHost() && session == SynchronizationCoordinator!.SessionWireIdentity && _joins.Is(peer, PeerJoinPhase.Ready) && request > 0 && AllowRequest(_baselineRequests, peer, 500))
        {
            PublishWorldTopology();
            SynchronizationCoordinator!.ResetCommandsForRecovery(peer);
            // Reliable item snapshots already precede this movement baseline when their versions match.
            if (ItemsNeedPublication(GameWorld.Players[peer]) && !SendItems(peer)) return;
            using var entityMap = NetworkEntityMap();
            if (RpcId(peer, nameof(ReceiveNetworkEntityMap), SynchronizationCoordinator.SessionWireIdentity, entityMap) != Error.Ok ||
                RpcId(peer, nameof(ReceiveBaseline), request, SynchronizationCoordinator.Baseline()) != Error.Ok ||
                !SendProjectileBaseline(peer))
                DepartPeer(peer, "Movement recovery send failed.");
        }
    }
    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveBaseline(long request, byte[] payload)
    {
        if (IsHostMessage() && _clientJoin.Phase == ClientJoinPhase.Ready)
            SynchronizationCoordinator?.Receive(payload, true, request);
    }
    public void FailSession(string reason)
    {
        if (_stopped) return;
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Session failure reported: reason={reason}");
        Failed?.Invoke(reason);
    }

    public void StopSession()
    {
        if (_stopped) return;
        _stopped = true;
        if (GameWorld != null) GameWorld.EntitySpawned -= PrepareGameplayReplication;
        WeaponFeedback = null;
        ClearTrading();
        ClearCraftingNetwork();
        ClearStationDocking();
        ClearScanner();
        ClearGameplay();
        ClearWeapons();
        ClearItems();
        ClearAsteroids();
        _sentDiscoveryRevision.Clear();
        _pendingFieldDescriptors.Clear();
        _expectedFieldDescriptors = -1;
        SynchronizationCoordinator?.Stop();
        _baselineRequests.Clear(); _timingRequests.Clear();
        if (_heartbeat != null)
        {
            _heartbeat.Stop();
            _heartbeat.Failed -= FailSession;
            _heartbeat.PeerTimedOut -= DepartPeer;
        }
        ProcessMode = ProcessModeEnum.Disabled;
        _joins?.Clear();
        _clientJoin?.Stop();
        Failed = null;
        SessionReady = null;
        InitializationProgress = null;
        _initializationSteps.Clear();
        MembershipChanged = null;
        LocalJoined = null;
        try
        {
            _activeNetwork?.Cleanup();
        }
        catch (Exception e)
        {
            Log.Error("Network cleanup failed.", e);
        }
        finally
        {
            if (_configuredApi && Multiplayer is SceneMultiplayer api)
            {
                api.PeerAuthenticating -= AuthenticatePeer;
                api.PeerAuthenticationFailed -= AuthenticationFailed;
                api.PeerDisconnected -= PeerLeft;
                api.PeerConnected -= PeerJoined;
                api.AuthCallback = _previousAuthCallback;
                api.AuthTimeout = _previousAuthTimeout;
                api.AllowObjectDecoding = _previousObjectDecoding;
                if (!api.HasMultiplayerPeer() && GodotObject.IsInstanceValid(_previousPeer))
                    api.MultiplayerPeer = _previousPeer;
                _previousPeer = null;
                _configuredApi = false;
            }
        }
        Log.Info("Network session stopped.");
    }

    protected override void OnExitTree() => StopSession();
    public bool IsHost() => !_stopped && _startup?.Role == NetworkRole.Host && IsConnected();
    public bool IsConnected() => !_stopped && Multiplayer.HasMultiplayerPeer() &&
        Multiplayer.MultiplayerPeer.GetConnectionStatus() == MultiplayerPeer.ConnectionStatus.Connected;
}
