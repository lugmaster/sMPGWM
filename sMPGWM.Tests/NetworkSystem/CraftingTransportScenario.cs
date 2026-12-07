using System.Reflection;
using System.Text.Json;
using Godot;
using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using Session = sMPGWM.Tests.NetworkSystem.TradingTransportScenario.Session;

namespace sMPGWM.Tests.NetworkSystem;

public static class CraftingTransportScenario
{
    public static async Task<int> Run(Node host, string output, string mode, int port)
    {
        var evidence = new List<string>();
        try
        {
            if (mode == "server") await Server(host, output, port, evidence);
            else if (mode == "observer") await Observer(host, output, port, evidence);
            else await Client(host, output, port, evidence);
            Write(output, mode + ".json", new { passed = true, transport = "ENet", participants = 3, evidence });
            return 0;
        }
        catch (Exception error)
        {
            Write(output, mode + ".json", new { passed = false, error = error.ToString(), evidence });
            LogManager.Error("Scenario failed.", error, channel: nameof(CraftingTransportScenario));
            return 1;
        }
    }

    private static async Task Server(Node host, string output, int port, List<string> evidence)
    {
        using var session = await Session.Start(host, false, port);
        var network = session.Network;
        var world = network.GameWorld;
        SpaceStationInstance? station = null;
        foreach (var candidate in world.SpaceStations)
            if (candidate.Definition.Id == "refinery_station") { station = candidate; break; }
        Require(station != null, "Generated world must contain the existing refinery station.");
        Mark(output, "server.ready");
        await session.Until(() => Exists(output, "client.ready") && Exists(output, "observer.ready") &&
            world.Players.Count == 3, "three participants");
        var clientPeer = int.Parse(File.ReadAllText(Path.Combine(output, "client.peer")));
        var observerPeer = int.Parse(File.ReadAllText(Path.Combine(output, "observer.peer")));
        foreach (var owner in world.Players.Values)
            Require(world.ItemStore.CreateItems(owner.ControlledShip!.InventoryController.ItemContainer, "mixed_gases", 6) ==
                    InventoryResult.Success, "Host fixture component seed failed.");
        await TradingTransportScenario.DockAll(session, station!);
        network.OpenCrafting(station!.Id);
        await session.Until(() => network.CurrentCrafting != null, "host crafting view");
        Mark(output, "docked");
        await session.Until(() => Exists(output, "client.open") && Exists(output, "observer.open"), "all crafting views");
        Require(network.RequestCraft(RecipeIndex("oxygen_recipe"), 1), "Host oxygen production request failed.");
        await session.Until(() => !network.CraftingPending, "host production acceptance");
        Require(network.CraftingFeedback == "Production queued.", "Host production was rejected: " + network.CraftingFeedback);
        await session.Until(() => Exists(output, "client.canceled"), "remote queue cancellation");
        var client = world.Players[clientPeer];
        Require(world.Crafting.TryGet(station.Id, client.Account!.RuntimeId, out var queue), "Client authoritative queue missing.");
        Require(queue.TotalExecutions <= 1, "Cancellation left unstarted units queued.");
        await session.Until(() => queue.TotalExecutions == 0, "production continues after client closes menu");
        Require(Quantity(queue.Collection.InventorySnapshot, "hydrogen") == 1, "Duplicate enqueue or cancellation changed completed amount.");
        Require(Quantity(queue.Collection.InventorySnapshot, "oxygen") == 0, "Client received host's output.");
        Mark(output, "completed");
        await session.Until(() => Exists(output, "client.picked-up") && Exists(output, "observer.queued"), "collection and destruction setup");
        Require(Quantity(queue.Collection.InventorySnapshot, "hydrogen") == 0, "Pickup did not remove station output.");
        Require(world.Crafting.TryGet(station.Id, world.Players[observerPeer].Account!.RuntimeId, out var observerQueue) &&
                observerQueue.TotalExecutions == 2, "Observer pending work was not accepted independently.");
        Require(Quantity(network.CurrentCrafting!.InventorySnapshot, "oxygen") == 1, "Host output was not private and retained.");
        world.DamageSpaceStation(station.Id, 1_000_000, Math.Max(0, network.SynchronizationCoordinator!.CompletedTick) / 60d);
        Require(station.Runtime.Destroyed, "Station destruction failed.");
        Require(!world.Crafting.TryGet(station.Id, client.Account.RuntimeId, out _) &&
                !world.Crafting.TryGet(station.Id, world.Players[observerPeer].Account!.RuntimeId, out _),
            "Destroyed station retained player queues.");
        evidence.Add("Host reserved components, refunded canceled production, then completed one new unit for its owning account.");
        evidence.Add("Station destruction removed host completed output and another player's active/pending work.");
        Mark(output, "destroyed");
        await session.Until(() => Exists(output, "client.done") && Exists(output, "observer.done"), "client destruction convergence");
        Mark(output, "server.done");
    }

    private static async Task Client(Node host, string output, int port, List<string> evidence)
    {
        using var session = await Session.Start(host, true, port);
        var network = session.Network;
        var owner = network.GameWorld.LocalParticipant!;
        File.WriteAllText(Path.Combine(output, "client.peer"), owner.ControllingPeerId.ToString());
        Mark(output, "client.ready");
        await Open(session, output);
        var cargo = owner.ControlledShip!.InventoryController;
        var initialGas = Quantity(cargo.InventorySnapshot, "mixed_gases");
        var initialHydrogen = Quantity(cargo.InventorySnapshot, "hydrogen");
        var initialBalance = owner.Account!.Balance;
        var fee = GameplayDefinitions.Current.CraftingRecipes.GetById("hydrogen_recipe").CraftingFee;
        var phase = "enqueue";
        var observed = new HashSet<string>();
        string? atomicFailure = null;
        cargo.Changed += snapshot =>
        {
            var view = network.CurrentCrafting;
            if (phase == "enqueue" && Quantity(snapshot, "mixed_gases") == initialGas - 3 && observed.Add(phase))
            {
                if (owner.Account.Balance != initialBalance - fee * 3 || view?.TotalExecutions != 3)
                    atomicFailure = "Enqueue inventory observer saw partial wallet/queue state.";
            }
            else if (phase == "cancel" && Quantity(snapshot, "mixed_gases") == initialGas && observed.Add(phase))
            {
                if (owner.Account.Balance != initialBalance || view?.TotalExecutions != 0)
                    atomicFailure = "Cancel inventory observer saw partial refund/queue state.";
            }
            else if (phase == "pickup" && Quantity(snapshot, "hydrogen") == initialHydrogen + 1 && observed.Add(phase))
            {
                if (owner.Account.Balance != initialBalance - fee || view == null || Quantity(view.InventorySnapshot, "hydrogen") != 0)
                    atomicFailure = "Pickup inventory observer saw station output still present.";
            }
        };
        Mark(output, "client.open");
        Require(network.RequestCraft(RecipeIndex("hydrogen_recipe"), 3), "Remote enqueue request failed.");
        var enqueue = Pending(network);
        Replay(network, enqueue);
        Replay(network, enqueue);
        await session.Until(() => !network.CraftingPending, "remote enqueue result");
        Require(network.CraftingFeedback == "Production queued.", "Enqueue rejected: " + network.CraftingFeedback);
        Require(network.CurrentCrafting!.TotalExecutions == 3 && owner.Account.Balance == initialBalance - fee * 3 &&
                Quantity(cargo.InventorySnapshot, "mixed_gases") == initialGas - 3, "Enqueue aggregate differs from one accepted batch.");
        Replay(network, enqueue);
        for (var index = 0; index < 4; index++) await session.Frame();
        Require(owner.Account.Balance == initialBalance - fee * 3 && network.CurrentCrafting.TotalExecutions == 3,
            "Completed enqueue replay duplicated work or fees.");
        phase = "cancel";
        Require(network.RequestCancelAllCrafting(), "Cancel request failed.");
        var cancel = Pending(network);
        Replay(network, cancel);
        await session.Until(() => !network.CraftingPending, "remote cancel result");
        Require(network.CraftingFeedback == "All production canceled.", "Cancel rejected: " + network.CraftingFeedback);
        Require(owner.Account.Balance == initialBalance && network.CurrentCrafting!.TotalExecutions == 0 &&
                Quantity(cargo.InventorySnapshot, "mixed_gases") == initialGas, "Cancellation refund did not converge.");
        Replay(network, cancel);
        for (var index = 0; index < 4; index++) await session.Frame();
        Require(owner.Account.Balance == initialBalance, "Cancellation replay duplicated refund.");
        phase = "restart";
        Require(network.RequestCraft(RecipeIndex("hydrogen_recipe"), 1), "Restart request failed.");
        await session.Until(() => !network.CraftingPending, "restart result");
        Require(network.CurrentCrafting!.TotalExecutions == 1 && owner.Account.Balance == initialBalance - fee,
            "Restart did not reserve one execution.");
        phase = "closed";
        network.CloseCrafting();
        Mark(output, "client.canceled");
        await session.Until(() => Exists(output, "completed"), "host completion while menu closed");
        network.OpenCrafting(owner.ControlledShip.Docking.StationId);
        await session.Until(() => network.CurrentCrafting != null, "reopened collection");
        Require(network.CurrentCrafting!.TotalExecutions == 0 && Quantity(network.CurrentCrafting.InventorySnapshot, "hydrogen") == 1 &&
                Quantity(network.CurrentCrafting.InventorySnapshot, "oxygen") == 0, "Reopened collection is not private or exact.");
        var item = Find(network.CurrentCrafting.InventorySnapshot, "hydrogen");
        File.WriteAllText(Path.Combine(output, "client.output-id"), item.Id.Value.ToString());
        Mark(output, "client.output-ready");
        await session.Until(() => Exists(output, "observer.privacy-checked"), "cross-player pickup rejection");
        phase = "pickup";
        Require(network.RequestCraftingPickup(item.Id, 1), "Pickup request failed.");
        var pickup = Pending(network);
        Replay(network, pickup);
        await session.Until(() => !network.CraftingPending, "pickup aggregate");
        Require(network.CraftingFeedback == "Items collected.", "Pickup rejected: " + network.CraftingFeedback);
        Replay(network, pickup);
        for (var index = 0; index < 6; index++) await session.Frame();
        Require(Quantity(cargo.InventorySnapshot, "hydrogen") == initialHydrogen + 1 &&
                Quantity(network.CurrentCrafting!.InventorySnapshot, "hydrogen") == 0, "Pickup replay duplicated output.");
        Require(atomicFailure == null, atomicFailure ?? "Atomic observers failed.");
        Require(observed.Contains("enqueue") && observed.Contains("cancel") && observed.Contains("pickup"),
            "Inventory observers did not exercise every aggregate transition.");
        evidence.Add("Real RPC enqueue, cancel and pickup were each replayed before and after acknowledgment without duplication.");
        evidence.Add("Inventory observers saw coherent wallet, queue and collection state for every accepted transaction.");
        evidence.Add("Closing/reopening the menu preserved production and revealed exactly one private completed item.");
        Mark(output, "client.picked-up");
        await session.Until(() => Exists(output, "destroyed") && network.CurrentCrafting == null && !owner.ControlledShip.Docking.IsDocked,
            "replicated station destruction");
        Mark(output, "client.done");
        await session.Until(() => Exists(output, "server.done"), "server acceptance");
    }

    private static async Task Observer(Node host, string output, int port, List<string> evidence)
    {
        using var session = await Session.Start(host, true, port);
        var network = session.Network;
        var owner = network.GameWorld.LocalParticipant!;
        File.WriteAllText(Path.Combine(output, "observer.peer"), owner.ControllingPeerId.ToString());
        Mark(output, "observer.ready");
        await Open(session, output);
        var balance = owner.Account!.Balance;
        var gas = Quantity(owner.ControlledShip!.InventoryController.InventorySnapshot, "mixed_gases");
        Mark(output, "observer.open");
        Require(network.RequestCraft(RecipeIndex("vulcan_mk1_recipe"), 1), "Unavailable recipe probe was not sent.");
        await session.Until(() => !network.CraftingPending, "unavailable recipe rejection");
        Require(network.CraftingFeedback == "Recipe is unavailable at this station." && owner.Account.Balance == balance,
            "Host did not enforce explicit station recipe list.");
        await session.Until(() => Exists(output, "client.output-ready"), "private output challenge");
        Require(network.CurrentCrafting!.TotalExecutions == 0 && Empty(network.CurrentCrafting.InventorySnapshot),
            "Observer received another player's production state.");
        var foreignId = ItemEntityId.FromNetwork(long.Parse(File.ReadAllText(Path.Combine(output, "client.output-id"))));
        Require(network.RequestCraftingPickup(foreignId, 1), "Cross-player pickup probe was not sent.");
        await session.Until(() => !network.CraftingPending, "cross-player pickup rejection");
        Require(network.CraftingFeedback == CraftingResult.UnknownItem.ToString() && Empty(network.CurrentCrafting!.InventorySnapshot) &&
                owner.Account.Balance == balance && Quantity(owner.ControlledShip.InventoryController.InventorySnapshot, "mixed_gases") == gas,
            "Cross-player pickup changed observer state.");
        evidence.Add("Station recipe authorization and foreign-item pickup were rejected by the host without changing inventory/currency.");
        evidence.Add("A second client never received the first client's queue or host/client finished output.");
        Mark(output, "observer.privacy-checked");
        await session.Until(() => Exists(output, "client.picked-up"), "first client collection");
        Require(network.RequestCraft(RecipeIndex("oxygen_recipe"), 2), "Observer independent queue request failed.");
        await session.Until(() => !network.CraftingPending, "observer production acceptance");
        Require(network.CurrentCrafting!.TotalExecutions == 2, "Observer queue was not independent.");
        var charged = owner.Account.Balance;
        Mark(output, "observer.queued");
        await session.Until(() => Exists(output, "destroyed") && network.CurrentCrafting == null && !owner.ControlledShip.Docking.IsDocked,
            "observer station destruction");
        Require(owner.Account.Balance == charged, "Station destruction unexpectedly refunded lost work.");
        Mark(output, "observer.done");
        await session.Until(() => Exists(output, "server.done"), "server acceptance");
    }

    private static async Task Open(Session session, string output)
    {
        var owner = session.Network.GameWorld.LocalParticipant!;
        await session.Until(() => Exists(output, "docked") && owner.ControlledShip!.Docking.IsDocked &&
            Quantity(owner.ControlledShip.InventoryController.InventorySnapshot, "mixed_gases") >= 6, "docking and seeded components");
        session.Network.OpenCrafting(owner.ControlledShip!.Docking.StationId);
        await session.Until(() => session.Network.CurrentCrafting != null, "crafting view");
    }

    private static CraftingCommand Pending(NetworkManager network) =>
        (CraftingCommand)typeof(NetworkManager).GetField("_pendingCraftingCommand", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(network)!;

    private static void Replay(NetworkManager network, CraftingCommand command)
    {
        using var payload = CraftingCommandCodec.Encode(command);
        Require(network.RpcId(1, "ReceiveCrafting", payload) == Error.Ok, "Crafting replay send failed.");
    }

    private static int RecipeIndex(string id)
    {
        var recipes = GameplayDefinitions.Current.CraftingRecipes.All;
        for (var index = 0; index < recipes.Count; index++) if (recipes[index].Id == id) return index;
        throw new InvalidOperationException("Missing recipe " + id);
    }

    private static long Quantity(InventorySnapshot inventory, string id)
    {
        long quantity = 0;
        foreach (var item in inventory.Slots) if (item?.DefinitionId == id) quantity += item.Count;
        return quantity;
    }

    private static bool Empty(InventorySnapshot inventory)
    {
        foreach (var item in inventory.Slots) if (item != null) return false;
        return true;
    }

    private static ItemEntity Find(InventorySnapshot inventory, string id)
    {
        foreach (var item in inventory.Slots) if (item?.DefinitionId == id) return item;
        throw new InvalidOperationException("Missing item " + id);
    }

    private static void Write(string output, string name, object value) => File.WriteAllText(Path.Combine(output, name), JsonSerializer.Serialize(value));
    private static bool Exists(string output, string name) => File.Exists(Path.Combine(output, name));
    private static void Mark(string output, string name) => File.WriteAllText(Path.Combine(output, name), "ready");
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
