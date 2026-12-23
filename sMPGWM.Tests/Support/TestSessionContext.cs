using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.Support;

internal sealed class TestSessionContext : IDisposable
{
    private static NetworkStartupData? _layout;
    private static NetworkStartupData Layout => _layout ??= PrepareLayout();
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
            GameSession = GameSessionFactory.Create(_scope, _parent, UiCanvas, SceneWorld, Layout, coordinator);
            GameWorld.BindLocalPeer(_multiplayer.GetUniqueId());
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // Reuse generation inputs only. Each session installs its own stations, stock, ships and player state.
    private static NetworkStartupData PrepareLayout()
    {
        SpaceStationPreparation.Prepare(GameplayDefinitions.Current.SpaceStations.All);
        var universe = UniverseGenerator.GenerateDefault();
        var population = UniversePopulation.AtSpawn(DevelopmentWorldFixture.Create(
            developmentLoadout: true, GameConfig.UseDevSpawningFixture, 0), universe.SpawnPosition);
        var stations = new List<SpaceStationSnapshot>();
        var seen = new HashSet<int>();
        foreach (var station in WorldStationPopulation.Generate(universe, population))
            if (seen.Add(station.DefinitionIndex)) stations.Add(station);
        return new NetworkStartupData(NetworkRole.Host, NetworkType.Lan, 10, 100)
        {
            Universe = universe, Population = population, Stations = [.. stations],
            AsteroidLayout = new AsteroidFieldLayout(0, 1, [], [])
        };
    }

    internal static void InstallStations(GameWorld world)
    {
        world.InstallUniverse(Layout.Universe!);
        Assert.That(world.ApplySpaceStations(Layout.Stations, true), Is.True);
    }

    internal SpaceStationInstance SpawnAndDock(string stationType, out long tick)
    {
        var world = GameWorld;
        var network = GameSession.NetworkManager;
        world.EnrollPlayer(1, "test:" + stationType);
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = world.LocalParticipant!.ControlledShip!;
        Assert.That(ship.ShipRuntime.TryToggleWeaponSystems(ship.ShipRuntime.AuthoritativeTick), Is.True);
        foreach (var station in world.SpaceStations)
        {
            if (station.Definition.Id != stationType) continue;
            ship.GlobalPosition = station.Position;
            Assert.That(network.RequestStationPermission(station.Id), Is.True);
            ship.Teleport(station.GetHubPosition(ship.Docking.HubIndex), ship.GlobalRotation, Vector2.Zero);
            Assert.That(network.RequestStationLanding(), Is.True);
            tick = ship.Docking.LandingStartTick + StationDockingRules.LandingDurationTicks;
            world.StepStationDocking(new(tick));
            Assert.That(ship.Docking.IsDocked, Is.True);
            return station;
        }
        throw new AssertionException($"Missing station of type {stationType}.");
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
