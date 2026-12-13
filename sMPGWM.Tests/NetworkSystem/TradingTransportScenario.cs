using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System.Text.Json;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.NetworkSystem;

public static class TradingTransportScenario
{
    public static async Task<int> Run(Node host, string output, string mode, int port)
    {
        try
        {
            if (OS.GetEnvironment("SMPGWM_TRADING_SCENARIO") == "upgrading")
                await UpgradeTransportScenario.Run(host, output, mode, port);
            else if (mode == "server") await Server(host, output, port);
            else await Client(host, output, port);
            File.WriteAllText(Path.Combine(output, mode + ".json"), JsonSerializer.Serialize(new { passed = true, transport = "ENet" }));
            return 0;
        }
        catch (Exception error)
        {
            File.WriteAllText(Path.Combine(output, mode + ".json"), JsonSerializer.Serialize(new { passed = false, error = error.ToString() }));
            LogManager.Error("Scenario failed.", error, channel: "TradingTransportScenario");
            return 1;
        }
    }

    private static async Task Server(Node host, string output, int port)
    {
        using var session = await Session.Start(host, false, port);
        var network = session.Network;
        var world = network.GameWorld;
        var station = world.SpaceStations[0];
        var trader = world.Traders[station.Id];
        var slot = Cheapest(trader.Catalogue);
        Require(trader.Catalogue.Count > 0, "Generated station has no resources.");
        Mark(output, "server.ready");
        await session.Until(() => Exists(output, "client.ready"), "client readiness");
        await session.Until(() => world.Players.Count == 2, "two players");
        await DockAll(session, station);
        network.OpenTrading(station.Id);
        await session.Until(() => network.CurrentTrader != null, "host offers");
        Mark(output, "docked");
        await session.Until(() => Exists(output, "bought-sold"), "remote buy/sell");
        await session.Until(() => network.CurrentTrader!.Revision == trader.Revision, "host quote after remote sale");
        var definition = trader.Catalogue[slot];
        while (trader.Stock[slot] > 1)
        {
            var stack = FindStack(network.CurrentTrader!.InventorySnapshot, definition);
            var quantity = Math.Min(stack.Count, trader.Stock[slot] - 1);
            Require(network.RequestTrade(definition, stack.Id, quantity, true), "host drain request");
            await session.Until(() => !network.TradePending, "host drain result");
            Require(network.TradeFeedback == "Trade completed.", "Host stack drain failed: " + network.TradeFeedback);
        }
        var lastStack = FindStack(network.CurrentTrader!.InventorySnapshot, definition).Id;
        Require(trader.Stock[slot] == 1, $"Host must leave exactly one item: {network.TradeFeedback}; stock={trader.Stock[slot]}, balance={world.LocalParticipant!.Account!.Balance}");
        Mark(output, "one-left");
        await session.Until(() => Exists(output, "compete"), "competing request");
        Require(network.RequestTrade(definition, lastStack, 1, true), "host competing request");
        await session.Until(() => !network.TradePending && Exists(output, "competition.done"), "competing results");
        Require(trader.Stock[slot] == 0, "Exactly one last-item purchase must commit.");
        var money = trader.Account.Balance;
        world.StepTraders(trader.NextReplenishmentTick);
        Require(trader.Stock[slot] == trader.RestockTarget && trader.Account.Balance == money, "Refill changed money or missed stock.");
        Mark(output, "refilled");
        await session.Until(() => Exists(output, "reconnect.start"), "reconnect start");
        await session.Until(() => world.Players.Count == 1, "disconnect cleanup");
        Mark(output, "disconnected");
        await session.Until(() => Exists(output, "client.done"), "reconnected client result");
        Require(world.Players.Count == 2, "Reconnected player missing.");
        Mark(output, "server.done");
    }

    private static async Task Client(Node host, string output, int port)
    {
        long balance;
        long accountId;
        int originalPeer;
        using (var session = await Session.Start(host, true, port))
        {
            var network = session.Network;
            var owner = network.GameWorld.LocalParticipant!;
            Require(owner.Account?.Balance == 10000, "Client grant must arrive with readiness.");
            originalPeer = owner.ControllingPeerId;
            accountId = owner.Account!.RuntimeId;
            Mark(output, "client.ready");
            await session.Until(() => Exists(output, "docked") && owner.ControlledShip!.Docking.IsDocked, "replicated docking");
            network.OpenTrading(owner.ControlledShip!.Docking.StationId);
            await session.Until(() => network.CurrentTrader != null, "remote offers");
            var view = network.CurrentTrader!;
            var slot = Cheapest(view.Definitions);
            var definition = view.Definitions[slot];
            var originalStock = view.Stock[slot];
            var resource = (sMPGWM.Scripts.ItemSystem.ResourceItemDefinition)GameplayDefinitions.Current.Items.All[definition];
            var prices = GameplayDefinitions.Current.TradingPolicy;
            var buy = ResourcePricing.PurchaseUnitPrice(resource, prices);
            var sell = ResourcePricing.SaleUnitPrice(resource, prices);
            Require(network.RequestTrade(definition, FindStack(network.CurrentTrader!.InventorySnapshot, definition).Id, 2, true), "client purchase request");
            await session.Until(() => !network.TradePending, "client purchase result");
            Require(owner.Account.Balance == 10000 - buy * 2 && network.CurrentTrader!.Stock[slot] == originalStock - 2,
                "Purchase aggregate did not converge.");
            Require(network.RequestTrade(definition, FindStack(owner.ControlledShip!.InventoryController.InventorySnapshot, definition).Id, 1, false), "client sale request");
            await session.Until(() => !network.TradePending, "client sale result");
            Require(owner.Account.Balance == 10000 - buy * 2 + sell && network.CurrentTrader!.Stock[slot] == originalStock - 1,
                "Sale aggregate did not converge.");
            Mark(output, "bought-sold");
            await session.Until(() => Exists(output, "one-left") && network.CurrentTrader!.Stock[slot] == 1, "last-item quote");
            Require(network.RequestTrade(definition, FindStack(network.CurrentTrader!.InventorySnapshot, definition).Id, 1, true), "client competing request");
            Mark(output, "compete");
            await session.Until(() => !network.TradePending && network.CurrentTrader!.Stock[slot] == 0, "last-item convergence");
            Mark(output, "competition.done");
            await session.Until(() => Exists(output, "refilled") && network.CurrentTrader!.Stock[slot] == network.CurrentTrader.RestockTarget,
                "remote replenishment");
            balance = owner.Account.Balance;
            Mark(output, "reconnect.start");
        }
        await Wait(host, () => Exists(output, "disconnected"), "host disconnect acknowledgment");
        using (var reconnect = await Session.Start(host, true, port))
        {
            var owner = reconnect.Network.GameWorld.LocalParticipant!;
            Require(owner.ControllingPeerId != originalPeer, "Reconnect reused peer ID; scenario needs a new binding.");
            Require(owner.Account?.RuntimeId == accountId && owner.Account.Balance == balance,
                "Reconnect did not preserve the account or regranted currency.");
            Mark(output, "client.done");
            await reconnect.Until(() => Exists(output, "server.done"), "server acceptance");
        }
    }

    internal static async Task DockAll(Session session, SpaceStationInstance station)
    {
        var world = session.Network.GameWorld;
        foreach (var owner in world.Players.Values)
        {
            var ship = owner.ControlledShip!;
            ship.Position = station.Position + new Vector2(400, 0);
        }
        await session.Frame();
        foreach (var owner in world.Players.Values)
        {
            var ship = owner.ControlledShip!;
            var tick = Math.Max(0, session.Network.SynchronizationCoordinator!.CompletedTick);
            Require(world.RequestLandingPermission(ship, station.Id, tick) == StationDockingResult.Granted, "Docking permission denied.");
            ship.Position = station.Position + station.Definition.HubPoints[ship.Docking.HubIndex];
            Require(world.TryLand(ship, tick) == StationDockingResult.Landed, "Docking failed.");
        }
        await session.Until(() =>
        {
            foreach (var owner in world.Players.Values) if (!owner.ControlledShip!.Docking.IsDocked) return false;
            return true;
        }, "host docking");
    }

    internal static ItemEntity FindStack(InventorySnapshot inventory, int definition)
    {
        var id = GameplayDefinitions.Current.Items.All[definition].Id;
        foreach (var item in inventory.Slots) if (item?.DefinitionId == id) return item;
        throw new InvalidOperationException("Missing resource stack.");
    }

    internal static int Cheapest(IReadOnlyList<int> catalogue)
    {
        var selected = 0;
        var price = long.MaxValue;
        for (var i = 0; i < catalogue.Count; i++)
        {
            var item = (sMPGWM.Scripts.ItemSystem.ResourceItemDefinition)GameplayDefinitions.Current.Items.All[catalogue[i]];
            var cost = ResourcePricing.PurchaseUnitPrice(item, GameplayDefinitions.Current.TradingPolicy);
            if (cost < price) { selected = i; price = cost; }
        }
        return selected;
    }

    private static bool Exists(string directory, string name) => File.Exists(Path.Combine(directory, name));
    private static void Mark(string directory, string name) => File.WriteAllText(Path.Combine(directory, name), "ready");
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    private static async Task Wait(Node host, Func<bool> condition, string stage)
    {
        var deadline = Time.GetTicksMsec() + 90000;
        while (!condition())
        {
            if (Time.GetTicksMsec() > deadline) throw new TimeoutException(stage);
            await host.ToSignal(host.GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    internal sealed class Session : IDisposable
    {
        private readonly Node _host;
        private readonly Control _parent;
        private readonly UiCanvas _canvas;
        private readonly Node2D _world;
        private readonly SessionCoordinator _coordinator;
        private readonly List<string> _errors = new();
        private GameSession _session = null!;
        internal NetworkManager Network => _session.NetworkManager;
        internal UiCanvas Canvas => _canvas;

        private Session(Node host)
        {
            _host = host;
            _parent = new Control { Name = "TradingSession" };
            host.AddChild(_parent);
            _canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
            _parent.AddChild(_canvas);
            var container = new SubViewportContainer { Name = "WorldViewPortContainer" };
            _parent.AddChild(container);
            var viewport = new SubViewport { Name = "WorldViewport", Size = new Vector2I(1920, 1080), HandleInputLocally = false };
            container.AddChild(viewport);
            _world = GD.Load<PackedScene>("res://scenes/game/world_scene.tscn").Instantiate<Node2D>();
            viewport.AddChild(_world);
            _coordinator = new SessionCoordinator(() => _session.PlayerController.SetSessionActive(true),
                _errors.Add, error => _errors.Add(error.ToString()), (_, _) => { });
        }

        internal static async Task<Session> Start(Node host, bool client, int port)
        {
            var session = new Session(host);
            try
            {
                session._coordinator.SessionInitialization.PrepareDefinitions(GameConfig.EnsureCompatibilityData);
                await session._coordinator.SessionInitialization.PrepareAsteroidAssets((progress, cancellation) =>
                    AsteroidPreparation.PrepareAsync(session.Frame, progress, cancellation));
                var startup = new NetworkStartupData(client ? NetworkRole.Client : NetworkRole.Host, NetworkType.Lan,
                    10, 30000, Address: client ? "127.0.0.1" : "", Port: port)
                {
                    Population = DevelopmentWorldFixture.Create(true, false, 0),
                    AsteroidLayout = new AsteroidFieldLayout(0, 1, [], [])
                };
                session._coordinator.Start(scope => session._session = GameSessionFactory.Create(scope, session._parent,
                    session._canvas, session._world, startup, session._coordinator));
                session.Check();
                session.Network.CreateNetwork();
                await session.Until(() => session._coordinator.State == SessionState.Active, "session readiness");
                return session;
            }
            catch { session.Dispose(); throw; }
        }

        internal async Task Frame() => await _host.ToSignal(_host.GetTree(), SceneTree.SignalName.ProcessFrame);
        internal Task Until(Func<bool> condition, string stage) => Wait(_host, () => { Check(); return condition(); }, stage);
        private void Check() { if (_errors.Count != 0) throw new InvalidOperationException(string.Join("\n", _errors)); }
        public void Dispose() { _coordinator.Stop(); _parent.Free(); }
    }
}
