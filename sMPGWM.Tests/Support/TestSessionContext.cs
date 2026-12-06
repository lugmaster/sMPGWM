using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.Support;

internal sealed class TestSessionContext : IDisposable
{
    private readonly Node _parent = new();
    private readonly SessionScope _scope;
    private readonly MultiplayerApi? _multiplayer;
    private readonly MultiplayerPeer? _previousPeer;
    private readonly OfflineMultiplayerPeer _peer = new();
    private readonly List<Exception> _errors = new();
    private readonly List<string> _failures = new();
    private bool _disposed;

    internal GameSession GameSession { get; }
    internal UiCanvas UiCanvas { get; }
    internal Node2D SceneWorld { get; }
    internal GameWorld GameWorld => GameSession.NetworkManager.GameWorld;
    internal IReadOnlyList<Exception> Errors => _errors;
    internal IReadOnlyList<string> Failures => _failures;

    internal TestSessionContext()
    {
        _scope = new SessionScope(_errors.Add);
        try
        {
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(_parent);
            _multiplayer = _parent.Multiplayer;
            _previousPeer = _multiplayer.MultiplayerPeer;
            _multiplayer.MultiplayerPeer = _peer;
            SceneWorld = new Node2D();
            _parent.AddChild(SceneWorld);
            UiCanvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
            _parent.AddChild(UiCanvas);
            var coordinator = new SessionCoordinator(() => { }, _failures.Add, _errors.Add, (_, _) => { });
            coordinator.SessionInitialization.PrepareDefinitions(GameConfig.EnsureCompatibilityData);
            coordinator.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
            GameSession = GameSessionFactory.Create(_scope, _parent, UiCanvas, SceneWorld,
                new(NetworkRole.Host, NetworkType.Lan, 10, 100) { AsteroidLayout = new AsteroidFieldLayout(0, 1, [], []) }, coordinator);
            GameWorld.BindLocalPeer(_multiplayer.GetUniqueId());
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _scope.Dispose(); }
        finally
        {
            try
            {
                if (_multiplayer != null) _multiplayer.MultiplayerPeer = _previousPeer;
            }
            finally
            {
                try { _parent.Free(); }
                finally { _peer.Dispose(); }
            }
        }
    }
}
