using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Godot;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.WorldSystem;
using Array = Godot.Collections.Array;
using Session = sMPGWM.Tests.NetworkSystem.TradingTransportScenario.Session;

namespace sMPGWM.Tests.NetworkSystem;

public static class TradingClosureTransportScenario
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    public static async Task<int> Run(Node host, string output, string mode, int port)
    {
        var evidence = new List<object>();
        try
        {
            if (mode == "server") await Server(host, output, port, evidence);
            else await Client(host, output, mode, port, evidence);
            Write(output, mode + ".json", new { passed = true, transport = "ENet", scenario = "closure", participants = 4, evidence });
            return 0;
        }
        catch (Exception error)
        {
            Write(output, mode + ".json", new { passed = false, transport = "ENet", scenario = "closure", error = error.ToString(), evidence });
            LogManager.Error("Scenario failed.", error, channel: "TradingClosureTransportScenario");
            return 1;
        }
    }

    private static async Task Server(Node host, string output, int port, List<object> evidence)
    {
        using var session = await Session.Start(host, false, port);
        session.Canvas.SetNavigationEnabled(true);
        await session.Frame();
        var network = session.Network;
        var world = network.GameWorld;
        var station = world.SpaceStations[0];
        foreach (var candidate in world.SpaceStations)
            if (world.Traders.TryGetValue(candidate.Id, out var candidateTrader) && candidateTrader.Catalogue.Count > 0) { station = candidate; break; }
        var trader = world.Traders[station.Id];
        trader.SetReplenishmentDeadline(long.MaxValue);
        var slot = TradingTransportScenario.Cheapest(trader.Catalogue);
        var definition = trader.Catalogue[slot];
        var resource = (sMPGWM.Scripts.ItemSystem.ResourceItemDefinition)GameplayDefinitions.Current.Items.All[definition];
        var buy = ResourcePricing.PurchaseUnitPrice(resource, GameplayDefinitions.Current.TradingPolicy);
        var stock = trader.Stock[slot];
        var traderMoney = trader.Account.Balance;
        Write(output, "closure-plan.json", new { definition, stock, buy, traderMoney });
        Mark(output, "server.ready");
        await session.Until(() => Exists(output, "closer.ready") && Exists(output, "trader.ready") &&
            Exists(output, "observer.ready") && world.Players.Count == 4, "four participant readiness");
        var closerPeer = ReadPeer(output, "closer");
        var traderPeer = ReadPeer(output, "trader");
        var observerPeer = ReadPeer(output, "observer");
        var closer = world.Players[closerPeer];
        var buyer = world.Players[traderPeer];
        var observer = world.Players[observerPeer];
        var closerBalance = closer.Account!.Balance;
        var buyerBalance = buyer.Account!.Balance;
        var observerBalance = observer.Account!.Balance;
        var closerCargo = Quantity(closer, definition);
        var buyerCargo = Quantity(buyer, definition);
        var observerCargo = Quantity(observer, definition);
        var hostBalance = world.LocalParticipant!.Account!.Balance;
        await TradingTransportScenario.DockAll(session, station);
        await Open(session);
        Mark(output, "docked");
        await session.Until(() => Exists(output, "closer.open") && Exists(output, "trader.open") && Exists(output, "observer.open"), "all boarding menus");
        Record(evidence, "four_boarded", session, definition);

        TradeCommand? heldCommand = null;
        Array? heldReply = null;
        long heldRequest = 0;
        var heldFeedback = "";
        var replies = 0;
        try
        {
            network.HoldTradeExecution = (peer, command) =>
            {
                if (peer != closerPeer) return false;
                heldCommand = command;
                return true;
            };
            Mark(output, "reject.arm");
            await session.Until(() => heldCommand != null, "closer command queued at host");
            Record(evidence, "closer_command_held_before_execution", session, definition);
            Mark(output, "reject.queued");
            await session.Until(() => !closer.ControlledShip!.Docking.IsDocked && Exists(output, "reject.closed") &&
                Exists(output, "trader.first.done"), "closer liftoff and concurrent buyer commit");
            Require(closer.Account.Balance == closerBalance && Quantity(closer, definition) == closerCargo,
                "Queued closer trade changed money/cargo before release.");
            Require(trader.Stock[slot] == stock - 2 && buyer.Account.Balance == buyerBalance - 2 * buy,
                "Other buyer must commit while closer execution remains held.");
            Record(evidence, "other_buyer_committed_while_closer_undocked_and_request_held", session, definition);
            network.HoldTradeExecution = null;
            await session.Until(() => Exists(output, "reject.done"), "closed queued request rejected");
            Require(closer.Account.Balance == closerBalance && Quantity(closer, definition) == closerCargo,
                "Rejected closer request partially changed state.");
            Mark(output, "reject.verified");

            await DockOne(session, station, closer);
            Mark(output, "closer.redocked");
            await session.Until(() => Exists(output, "closer.reopened"), "retained closer menu reopened");
            network.TradingStateSender = (peer, request, feedback, state) =>
            {
                if (peer == closerPeer && request > 0)
                {
                    replies++;
                    if (heldReply == null)
                    {
                        heldReply = state.Duplicate(true);
                        heldRequest = request;
                        heldFeedback = feedback;
                    }
                    return Error.Ok;
                }
                return network.RpcId(peer, "ReceiveTradingState", network.SynchronizationCoordinator!.SessionWireIdentity,
                    request, feedback, state);
            };
            Mark(output, "commit.arm");
            await session.Until(() => heldReply != null, "committed serialized aggregate captured");
            Require(heldFeedback == "Trade completed." && closer.Account.Balance == closerBalance - buy &&
                Quantity(closer, definition) == closerCargo + 1 && trader.Stock[slot] == stock - 3,
                "Closer must commit exactly once before reply is delayed.");
            Record(evidence, "closer_committed_original_reply_withheld", session, definition);
            Close(session);
            Require(ActiveMenu(session) == null && !world.LocalParticipant.ControlledShip!.Docking.IsDocked,
                "Host close button did not close and lift off.");
            Mark(output, "commit.captured");
            await session.Until(() => Exists(output, "commit.closed") && !closer.ControlledShip!.Docking.IsDocked &&
                Exists(output, "trader.second.done") && Exists(output, "observer.converged"), "both closures and concurrent buyer/observer convergence");
            Require(trader.Stock[slot] == stock - 4 && buyer.Account.Balance == buyerBalance - 3 * buy,
                "Concurrent second buyer trade did not commit exactly once.");
            Require(ActiveMenu(session) == null, "Host menu reopened during observer publication.");
            await session.Until(() => replies >= 2, "natural retry while committed reply remains withheld");
            Require(closer.Account.Balance == closerBalance - buy && Quantity(closer, definition) == closerCargo + 1 &&
                trader.Stock[slot] == stock - 4, "Natural retry repeated the committed trade.");
            evidence.Add(new { stage = "natural_retry_while_reply_held", capturedReplies = replies,
                closerClosed = !closer.ControlledShip!.Docking.IsDocked, hostClosed = ActiveMenu(session) == null,
                stock = trader.Stock[slot], closerBalance = closer.Account.Balance, closerCargo = Quantity(closer, definition) });
            Record(evidence, "host_and_closer_closed_other_buyer_committed_observer_converged", session, definition);
            Require(network.RpcId(closerPeer, "ReceiveTradingState", network.SynchronizationCoordinator!.SessionWireIdentity,
                heldRequest, heldFeedback, heldReply!) == Error.Ok, "Delayed original reply send failed.");
            Mark(output, "commit.reply.sent");
            await session.Until(() => Exists(output, "commit.done"), "closed closer installs delayed aggregate");
            network.TradingStateSender = (peer, request, feedback, state) =>
            {
                if (peer == closerPeer && request == heldRequest) replies++;
                return network.RpcId(peer, "ReceiveTradingState", network.SynchronizationCoordinator!.SessionWireIdentity,
                    request, feedback, state);
            };
            var beforeReplayReplies = replies;
            Mark(output, "replay.arm");
            await session.Until(() => replies > beforeReplayReplies, "duplicate command replay response");
            Require(network.RpcId(closerPeer, "ReceiveTradingState", network.SynchronizationCoordinator!.SessionWireIdentity,
                heldRequest, heldFeedback, heldReply!) == Error.Ok, "Duplicate original reply send failed.");
            Mark(output, "replay.sent");
            await session.Until(() => Exists(output, "replay.done"), "duplicate command and reply leave closed UI stable");
            Require(closer.Account.Balance == closerBalance - buy && Quantity(closer, definition) == closerCargo + 1,
                "Duplicate request changed closer money/cargo.");
            Require(buyer.Account.Balance == buyerBalance - 3 * buy && Quantity(buyer, definition) == buyerCargo + 3,
                "Buyer final deltas are incorrect.");
            Require(observer.Account.Balance == observerBalance && Quantity(observer, definition) == observerCargo,
                "Observer private state changed.");
            Require(trader.Stock[slot] == stock - 4 && trader.Account.Balance == traderMoney + 4 * buy &&
                world.LocalParticipant.Account.Balance == hostBalance, "Final trader or host balance mismatch.");
            await DockOne(session, station, closer);
            Mark(output, "final.redocked");
            await session.Until(() => Exists(output, "closer.final") && Exists(output, "trader.final") && Exists(output, "observer.final"),
                "final client checks");
            evidence.Add(new { stage = "authoritative_final", closerQuantityDelta = 1, buyerQuantityDelta = 3,
                stockDelta = -4, closerBalanceDelta = -buy, buyerBalanceDelta = -3 * buy,
                traderBalanceDelta = 4 * buy, observerUnchanged = true, hostClosed = ActiveMenu(session) == null,
                duplicateResponses = replies, participants = world.Players.Count });
            Mark(output, "server.done");
        }
        finally
        {
            network.HoldTradeExecution = null;
            network.TradingStateSender = null;
            heldReply?.Dispose();
        }
    }

    private static async Task Client(Node host, string output, string role, int port, List<object> evidence)
    {
        using var session = await Session.Start(host, true, port);
        session.Canvas.SetNavigationEnabled(true);
        await session.Frame();
        var network = session.Network;
        var owner = network.GameWorld.LocalParticipant!;
        Write(output, role + ".ready", owner.ControllingPeerId);
        await session.Until(() => Exists(output, "docked") && owner.ControlledShip!.Docking.IsDocked, "replicated initial docking");
        using var plan = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "closure-plan.json")));
        var definition = plan.RootElement.GetProperty("definition").GetInt32();
        var stock = plan.RootElement.GetProperty("stock").GetInt64();
        var buy = plan.RootElement.GetProperty("buy").GetInt64();
        var balance = owner.Account!.Balance;
        var cargo = Quantity(owner, definition);
        var menu = await Open(session);
        var vendor = menu.Trading.GetNode<InventoryContainer>("%Inventories/StationInventory/InventoryContainer");
        var playerView = menu.Trading.GetNode<InventoryContainer>("%Inventories/PlayerInventory/InventoryContainer");
        var vendorCell = vendor.Cells[0];
        var cargoCell = playerView.Cells[0];
        Record(evidence, "boarded", session, definition);
        Mark(output, role + ".open");
        if (role == "closer")
        {
            await session.Until(() => Exists(output, "reject.arm"), "queued rejection arm");
            Buy(network, definition, 1);
            await session.Until(() => Exists(output, "reject.queued"), "host held queued command");
            Require(network.TradePending, "Queued command completed before close.");
            Close(session);
            await session.Until(() => !owner.ControlledShip!.Docking.IsDocked, "queued trade liftoff replication");
            Require(ActiveMenu(session) == null, "Queued close retained active menu.");
            Mark(output, "reject.closed");
            await session.Until(() => !network.TradePending, "rejected queued trade terminal reply");
            Require(network.TradeFeedback == "Trading access lost." && owner.Account.Balance == balance &&
                Quantity(owner, definition) == cargo && ActiveMenu(session) == null, "Queued close rejection changed state or reopened UI.");
            Record(evidence, "queued_trade_rejected_after_close", session, definition);
            Mark(output, "reject.done");
            await session.Until(() => Exists(output, "closer.redocked") && owner.ControlledShip!.Docking.IsDocked, "closer redocking");
            Require(ReferenceEquals(menu, await Open(session)), "Reopening replaced retained boarding menu.");
            Require(ReferenceEquals(vendorCell, vendor.Cells[0]) && ReferenceEquals(cargoCell, playerView.Cells[0]), "Reopening rebuilt retained cells.");
            Mark(output, "closer.reopened");
            await session.Until(() => Exists(output, "commit.arm"), "delayed commit arm");
            Buy(network, definition, 1);
            var original = (TradeCommand)typeof(NetworkManager).GetField("_pendingTradeCommand", PrivateInstance)!.GetValue(network)!;
            await session.Until(() => Exists(output, "commit.captured"), "host captured committed reply");
            Require(network.TradePending && owner.Account.Balance == balance && Quantity(owner, definition) == cargo,
                "Held aggregate leaked partial cargo/wallet or completed early.");
            Close(session);
            await session.Until(() => !owner.ControlledShip!.Docking.IsDocked, "committed trade liftoff replication");
            Require(network.TradePending && ActiveMenu(session) == null, "Close canceled committed request or failed to hide UI.");
            Record(evidence, "committed_request_pending_after_close", session, definition);
            Mark(output, "commit.closed");
            await session.Until(() => Exists(output, "commit.reply.sent") && !network.TradePending, "delayed original aggregate accepted");
            Require(owner.Account.Balance == balance - buy && Quantity(owner, definition) == cargo + 1 &&
                ActiveMenu(session) == null && network.CurrentTrader == null, "Delayed aggregate failed or reopened closed trading.");
            Record(evidence, "delayed_original_aggregate_installed_while_closed", session, definition);
            Mark(output, "commit.done");
            await session.Until(() => Exists(output, "replay.arm"), "duplicate command arm");
            using (var payload = TradeCommandCodec.Encode(original))
                Require(network.RpcId(1, "ReceiveTrade", payload) == Error.Ok, "Duplicate command send failed.");
            await session.Until(() => Exists(output, "replay.sent"), "duplicate reply sent");
            for (var frame = 0; frame < 10; frame++) await session.Frame();
            Require(!network.TradePending && owner.Account.Balance == balance - buy && Quantity(owner, definition) == cargo + 1 &&
                ActiveMenu(session) == null && network.CurrentTrader == null, "Duplicate command/reply changed settled closed state.");
            Record(evidence, "duplicate_command_and_reply_did_not_repeat_trade", session, definition);
            Mark(output, "replay.done");
            await session.Until(() => Exists(output, "final.redocked") && owner.ControlledShip!.Docking.IsDocked, "final redocking");
            Require(ReferenceEquals(menu, await Open(session)), "Final reopen replaced retained menu.");
            Require(ReferenceEquals(vendorCell, vendor.Cells[0]) && ReferenceEquals(cargoCell, playerView.Cells[0]), "Final reopen rebuilt cells.");
            Require(Stock(network.CurrentTrader!, definition) == stock - 4, "Reopened baseline retained delayed old trader state.");
            Record(evidence, "reopened_with_current_baseline_and_same_cells", session, definition);
        }
        else if (role == "trader")
        {
            await session.Until(() => Exists(output, "reject.queued"), "queued closer overlap");
            Buy(network, definition, 2);
            await session.Until(() => !network.TradePending, "first concurrent buyer result");
            Require(network.TradeFeedback == "Trade completed." && owner.Account.Balance == balance - 2 * buy &&
                Quantity(owner, definition) == cargo + 2, "First buyer aggregate mismatch.");
            Record(evidence, "bought_while_closer_request_held", session, definition);
            Mark(output, "trader.first.done");
            await session.Until(() => Exists(output, "commit.captured") && network.CurrentTrader != null &&
                Stock(network.CurrentTrader, definition) == stock - 3, "second overlap quote");
            Buy(network, definition, 1);
            await session.Until(() => !network.TradePending, "second concurrent buyer result");
            Require(network.TradeFeedback == "Trade completed." && owner.Account.Balance == balance - 3 * buy &&
                Quantity(owner, definition) == cargo + 3 && ActiveMenu(session) == menu, "Second buyer aggregate mismatch or UI closed.");
            Record(evidence, "bought_during_host_and_closer_closure_phase", session, definition);
            Mark(output, "trader.second.done");
            await session.Until(() => Exists(output, "final.redocked"), "final state barrier");
            Require(Stock(network.CurrentTrader!, definition) == stock - 4, "Buyer final stock mismatch.");
        }
        else if (role == "observer")
        {
            var snapshot = owner.ControlledShip!.InventoryController.InventorySnapshot;
            await session.Until(() => network.CurrentTrader != null && Stock(network.CurrentTrader, definition) == stock - 4,
                "observer receives both overlapping phases");
            Require(owner.Account.Balance == balance && Quantity(owner, definition) == cargo &&
                ReferenceEquals(snapshot, owner.ControlledShip.InventoryController.InventorySnapshot) &&
                ActiveMenu(session) == menu && !network.TradePending, "Observer private inventory changed or open menu was disrupted.");
            Record(evidence, "observer_converged_with_unchanged_private_inventory", session, definition);
            Mark(output, "observer.converged");
            await session.Until(() => Exists(output, "final.redocked"), "final observer barrier");
            Require(Stock(network.CurrentTrader!, definition) == stock - 4 && ActiveMenu(session) == menu,
                "Observer regressed after replay or reopening.");
        }
        else throw new ArgumentException("Unknown closure role: " + role);
        Record(evidence, "final", session, definition);
        Mark(output, role + ".final");
        await session.Until(() => Exists(output, "server.done"), "authoritative final acceptance");
    }

    private static async Task<StationBoardingMenu> Open(Session session)
    {
        typeof(UiCanvas).GetMethod("OpenBoarding", PrivateInstance)!.Invoke(session.Canvas,
            [session.Network.GameWorld.LocalParticipant!.ControlledShip!]);
        await session.Until(() => ActiveMenu(session) != null && session.Network.CurrentTrader != null &&
            ActiveMenu(session)!.Trading.GetNode<InventoryContainer>("%Inventories/StationInventory/InventoryContainer").Cells.Count > 0,
            "boarding UI baseline");
        for (var frame = 0; frame < 3; frame++) await session.Frame();
        return ActiveMenu(session)!;
    }

    private static void Close(Session session)
    {
        var menu = ActiveMenu(session) ?? throw new InvalidOperationException("No active boarding menu to close.");
        menu.GetNode<Button>("%CloseButton").EmitSignal(Button.SignalName.Pressed);
        Require(ActiveMenu(session) == null, "CloseButton did not release boarding immediately.");
    }

    private static StationBoardingMenu? ActiveMenu(Session session) =>
        (StationBoardingMenu?)typeof(UiCanvas).GetField("_boardingMenu", PrivateInstance)!.GetValue(session.Canvas);

    private static async Task DockOne(Session session, SpaceStationInstance station, PlayerSession owner)
    {
        var ship = owner.ControlledShip!;
        ship.Position = station.Position + new Vector2(400, 0);
        await session.Frame();
        var tick = session.Network.SynchronizationCoordinator!.CompletedTick;
        Require(session.Network.GameWorld.RequestLandingPermission(ship, station.Id, tick) == StationDockingResult.Granted,
            "Redocking permission denied.");
        ship.Position = station.Position + station.Definition.HubPoints[ship.Docking.HubIndex];
        Require(session.Network.GameWorld.TryLand(ship, tick) == StationDockingResult.Landed, "Redocking failed.");
        await session.Until(() => ship.Docking.IsDocked, "authoritative redocking");
    }

    private static void Buy(NetworkManager network, int definition, int quantity) =>
        Require(network.RequestTrade(definition, TradingTransportScenario.FindStack(network.CurrentTrader!.InventorySnapshot, definition).Id,
            quantity, true), "Purchase intent could not be submitted.");

    private static long Quantity(PlayerSession player, int definition)
    {
        var id = GameplayDefinitions.Current.Items.All[definition].Id;
        var count = 0L;
        foreach (var item in player.ControlledShip!.InventoryController.InventorySnapshot.Slots)
            if (item?.DefinitionId == id) count += item.Count;
        return count;
    }

    private static long Stock(TraderView view, int definition)
    {
        for (var index = 0; index < view.Definitions.Count; index++)
            if (view.Definitions[index] == definition) return view.Stock[index];
        throw new InvalidOperationException("Trading resource missing from view.");
    }

    private static void Record(List<object> evidence, string stage, Session session, int definition)
    {
        var network = session.Network;
        var owner = network.GameWorld.LocalParticipant!;
        evidence.Add(new { stage, physicsTick = network.SynchronizationCoordinator!.CompletedTick,
            wallet = owner.Account!.Balance, cargo = Quantity(owner, definition), docked = owner.ControlledShip!.Docking.IsDocked,
            pending = network.TradePending, menuOpen = ActiveMenu(session) != null,
            traderRevision = network.CurrentTrader?.Revision, stock = network.CurrentTrader == null ? (long?)null : Stock(network.CurrentTrader, definition) });
    }

    private static int ReadPeer(string output, string role) => int.Parse(File.ReadAllText(Path.Combine(output, role + ".ready")), CultureInfo.InvariantCulture);
    private static bool Exists(string output, string name) => File.Exists(Path.Combine(output, name));
    private static void Mark(string output, string name) => Write(output, name, true);
    private static void Write(string output, string name, object value)
    {
        var path = Path.Combine(output, name);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value));
        File.Move(path + ".tmp", path, true);
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
