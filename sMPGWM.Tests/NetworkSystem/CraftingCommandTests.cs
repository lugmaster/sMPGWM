using System.Reflection;
using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Tests.Support;
using Array = Godot.Collections.Array;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class CraftingCommandTests
{
    [Test]
    public void AuthoritativeQueueCancelCompleteAndPickupCommitOnceAndIgnoreReplay()
    {
        using var fixture = new Fixture();
        var network = fixture.Network;
        var player = fixture.Context.GameWorld.Players[1];
        var cargo = player.ControlledShip!.InventoryController;
        var account = player.Account!;
        var balance = account.Balance;
        var command = fixture.Command(1, CraftingAction.Enqueue, 3);
        using var enqueue = CraftingCommandCodec.Encode(command);
        Deliver(network, enqueue);
        Assert.That(account.Balance, Is.EqualTo(balance));
        fixture.Step();
        Assert.That(account.Balance, Is.EqualTo(balance - 3 * fixture.Recipe.CraftingFee));
        Assert.That(fixture.Queue.TotalExecutions, Is.EqualTo(3));
        var revision = cargo.Revision;
        Deliver(network, enqueue);
        fixture.Step();
        Assert.That(cargo.Revision, Is.EqualTo(revision));
        Assert.That(fixture.Queue.TotalExecutions, Is.EqualTo(3));
        using (var altered = CraftingCommandCodec.Encode(command with { Quantity = 4 })) Deliver(network, altered);
        fixture.Step();
        Assert.That(fixture.Queue.TotalExecutions, Is.EqualTo(3));
        using (var cancel = CraftingCommandCodec.Encode(fixture.Command(2, CraftingAction.CancelRecipe, 0))) Deliver(network, cancel);
        fixture.Step();
        Assert.That(fixture.Queue.TotalExecutions, Is.Zero);
        Assert.That(account.Balance, Is.EqualTo(balance));
        using (var restarted = CraftingCommandCodec.Encode(fixture.Command(3, CraftingAction.Enqueue, 1))) Deliver(network, restarted);
        fixture.Step();
        fixture.Tick = fixture.Queue.ActiveDeadlineTick;
        fixture.Step();
        Assert.That(fixture.Queue.TotalExecutions, Is.Zero);
        var output = fixture.Queue.Collection.InventorySnapshot.Occupied[0].Entity;
        var beforePickup = Count(cargo.InventorySnapshot, output.DefinitionId);
        using var pickup = CraftingCommandCodec.Encode(fixture.Command(4, CraftingAction.Pickup, output.Count) with { SourceItem = (long)output.Id.Value });
        Deliver(network, pickup);
        fixture.Step();
        Assert.That(fixture.Queue.Collection.InventorySnapshot.Occupied, Is.Empty);
        Assert.That(Count(cargo.InventorySnapshot, output.DefinitionId), Is.EqualTo(beforePickup + output.Count));
        var collectedRevision = cargo.Revision;
        Deliver(network, pickup);
        fixture.Step();
        Assert.That(cargo.Revision, Is.EqualTo(collectedRevision));
        Assert.That(account.Balance, Is.EqualTo(balance - fixture.Recipe.CraftingFee));
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void HostRejectsUnavailableRecipeStaleStateAndRequestsAfterMenuClosure()
    {
        using var fixture = new Fixture();
        var account = fixture.Context.GameWorld.Players[1].Account!;
        var balance = account.Balance;
        var forbidden = -1;
        var recipes = GameplayDefinitions.Current.CraftingRecipes.All;
        for (var index = 0; index < recipes.Count; index++)
            if (recipes[index].Id == "laser_mk1_recipe") forbidden = index;
        using (var request = CraftingCommandCodec.Encode(fixture.Command(1, CraftingAction.Enqueue, 1) with { Recipe = forbidden }))
            Deliver(fixture.Network, request);
        fixture.Step();
        Assert.That(fixture.Queue.TotalExecutions, Is.Zero);
        using (var stale = CraftingCommandCodec.Encode(fixture.Command(2, CraftingAction.Enqueue, 1) with { AccountRevision = account.Revision + 1 }))
            Deliver(fixture.Network, stale);
        fixture.Step();
        Assert.That(fixture.Queue.TotalExecutions, Is.Zero);
        using (var closed = CraftingCommandCodec.Encode(fixture.Command(3, CraftingAction.Enqueue, 1))) Deliver(fixture.Network, closed);
        fixture.Network.CloseCrafting();
        fixture.Step();
        Assert.That(fixture.Queue.TotalExecutions, Is.Zero);
        Assert.That(account.Balance, Is.EqualTo(balance));
        Assert.That(fixture.Network.CurrentCrafting, Is.Null);
    }

    [Test]
    public void LeavingMenuKeepsAcceptedProductionAndDestroyingStationRemovesAllWorkAndCollection()
    {
        using var fixture = new Fixture();
        Assert.That(fixture.Network.RequestCraft(fixture.RecipeIndex, 3), Is.True);
        fixture.Step();
        fixture.Network.CloseCrafting();
        fixture.Tick = fixture.Queue.ActiveDeadlineTick;
        fixture.Step();
        Assert.That(fixture.Queue.TotalExecutions, Is.EqualTo(2));
        Assert.That(fixture.Queue.Collection.InventorySnapshot.Occupied, Is.Not.Empty);
        fixture.Network.OpenCrafting(fixture.Station.Id);
        Assert.That(fixture.Network.CurrentCrafting!.InventorySnapshot.Occupied, Is.Not.Empty);
        fixture.Context.GameWorld.DamageSpaceStation(fixture.Station.Id, 1_000_000, fixture.Tick * SimulationTiming.DeltaSeconds);
        Assert.That(fixture.Queue.Destroyed, Is.True);
        Assert.That(fixture.Context.GameWorld.Crafting.TryGet(fixture.Station.Id,
            fixture.Context.GameWorld.Players[1].Account!.RuntimeId, out _), Is.False);
        Assert.That(fixture.Network.RequestCraft(fixture.RecipeIndex, 1), Is.True);
        fixture.Step();
        Assert.That(fixture.Network.CurrentCrafting, Is.Null);
    }

    [Test]
    public void HostPlansSubcomponentsOnlyWhenRequestedAndCommitsTheWholeChainOnce()
    {
        using var fixture = new Fixture("manufacturing_station", "replicator_engine_recipe");
        var world = fixture.Context.GameWorld;
        var player = world.Players[1];
        var cargo = player.ControlledShip!.InventoryController;
        Assert.That(world.ItemStore.CreateItems(cargo.ItemContainer, "copper", 2), Is.EqualTo(InventoryResult.Success));
        Assert.That(world.ItemStore.CreateItems(cargo.ItemContainer, "silicon", 1), Is.EqualTo(InventoryResult.Success));
        var balance = player.Account!.Balance;
        var copper = Count(cargo.InventorySnapshot, "copper");
        var silicon = Count(cargo.InventorySnapshot, "silicon");
        Assert.That(fixture.Network.RequestCraft(fixture.RecipeIndex, 1), Is.True);
        fixture.Step();
        Assert.That(fixture.Queue.TotalExecutions, Is.Zero);
        Assert.That(player.Account.Balance, Is.EqualTo(balance));
        var command = fixture.Command(2, CraftingAction.Enqueue, 1) with { CraftSubcomponents = true };
        using var request = CraftingCommandCodec.Encode(command);
        Deliver(fixture.Network, request);
        fixture.Step();
        var conductor = GameplayDefinitions.Current.CraftingRecipes.GetById("silicon_conductor_recipe");
        Assert.That(fixture.Queue.TotalExecutions, Is.EqualTo(2));
        Assert.That(fixture.Queue.ActiveRecipeId, Is.EqualTo(conductor.Id));
        Assert.That(player.Account.Balance, Is.EqualTo(balance - fixture.Recipe.CraftingFee - conductor.CraftingFee));
        Assert.That(Count(cargo.InventorySnapshot, "copper"), Is.EqualTo(copper - 2));
        Assert.That(Count(cargo.InventorySnapshot, "silicon"), Is.EqualTo(silicon - 1));
        Deliver(fixture.Network, request);
        using (var conflict = CraftingCommandCodec.Encode(command with { CraftSubcomponents = false })) Deliver(fixture.Network, conflict);
        fixture.Step();
        Assert.That(fixture.Queue.TotalExecutions, Is.EqualTo(2));
        fixture.Tick = fixture.Queue.ActiveDeadlineTick;
        fixture.Step();
        Assert.That(fixture.Queue.ActiveRecipeId, Is.EqualTo(fixture.Recipe.Id));
        Assert.That(Count(fixture.Queue.Collection.InventorySnapshot, "silicon_conductor"), Is.Zero);
        fixture.Tick = fixture.Queue.ActiveDeadlineTick;
        fixture.Step();
        Assert.That(fixture.Queue.TotalExecutions, Is.Zero);
        Assert.That(Count(fixture.Queue.Collection.InventorySnapshot, "replicator_engine"), Is.EqualTo(1));
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void CancelSelectedMiddleRecipeKeepsOtherWorkAndCancelAllStopsActiveProduction()
    {
        using var fixture = new Fixture();
        var recipes = GameplayDefinitions.Current.CraftingRecipes;
        var oxygen = recipes.GetIndexById("oxygen_recipe");
        var nitrogen = recipes.GetIndexById("nitrogen_recipe");
        var account = fixture.Context.GameWorld.Players[1].Account!;
        var balance = account.Balance;
        Assert.That(fixture.Network.RequestCraft(fixture.RecipeIndex, 3), Is.True);
        fixture.Step();
        var deadline = fixture.Queue.ActiveDeadlineTick;
        Assert.That(fixture.Network.RequestCraft(oxygen, 2), Is.True);
        fixture.Step();
        Assert.That(fixture.Network.RequestCraft(nitrogen, 1), Is.True);
        fixture.Step();
        Assert.That(fixture.Network.CurrentCrafting!.Queue.Length, Is.EqualTo(3));
        Assert.That(fixture.Network.RequestCancelCrafting(oxygen), Is.True);
        fixture.Step();
        var queue = fixture.Network.CurrentCrafting!.Queue;
        Assert.That(queue.Length, Is.EqualTo(2));
        Assert.That(queue[0], Is.EqualTo(new CraftingQueueEntry(fixture.RecipeIndex, fixture.RecipeIndex, 3)));
        Assert.That(queue[1], Is.EqualTo(new CraftingQueueEntry(nitrogen, nitrogen, 1)));
        Assert.That(fixture.Queue.ActiveDeadlineTick, Is.EqualTo(deadline));
        Assert.That(account.Balance, Is.EqualTo(balance - fixture.Recipe.CraftingFee * 3 - recipes.All[nitrogen].CraftingFee));
        Assert.That(fixture.Network.RequestCancelAllCrafting(), Is.True);
        fixture.Step();
        Assert.That(fixture.Queue.TotalExecutions, Is.Zero);
        Assert.That(fixture.Network.CurrentCrafting.Queue, Is.Empty);
        Assert.That(account.Balance, Is.EqualTo(balance));
        fixture.Tick = deadline;
        fixture.Step();
        Assert.That(fixture.Queue.Collection.InventorySnapshot.Occupied, Is.Empty);
    }

    [Test]
    public void CancelSubcomponentCancelsItsEntireRequestedDependencyChain()
    {
        using var fixture = new Fixture("manufacturing_station", "replicator_engine_recipe");
        var world = fixture.Context.GameWorld;
        var player = world.Players[1];
        Assert.That(world.ItemStore.CreateItems(player.InventoryController!.ItemContainer, "copper", 2), Is.EqualTo(InventoryResult.Success));
        Assert.That(world.ItemStore.CreateItems(player.InventoryController.ItemContainer, "silicon", 1), Is.EqualTo(InventoryResult.Success));
        var balance = player.Account!.Balance;
        Assert.That(fixture.Network.RequestCraft(fixture.RecipeIndex, 1, true), Is.True);
        fixture.Step();
        var conductor = GameplayDefinitions.Current.CraftingRecipes.GetIndexById("silicon_conductor_recipe");
        Assert.That(fixture.Network.CurrentCrafting!.Queue[0], Is.EqualTo(new CraftingQueueEntry(conductor, fixture.RecipeIndex, 1)));
        Assert.That(fixture.Network.CurrentCrafting.Queue[1], Is.EqualTo(new CraftingQueueEntry(fixture.RecipeIndex, fixture.RecipeIndex, 1)));
        Assert.That(fixture.Network.RequestCancelCrafting(conductor), Is.True);
        fixture.Step();
        Assert.That(fixture.Network.CurrentCrafting.Queue, Is.Empty);
        Assert.That(fixture.Queue.TotalExecutions, Is.Zero);
        Assert.That(player.Account.Balance, Is.EqualTo(balance));
    }

    [Test]
    public void CommandCodecRoundTripsSubcomponentFlagAndRejectsItForOtherActions()
    {
        var command = new CraftingCommand("epoch", 1, 1, 1, 1, CraftingAction.Enqueue, 1, 0, 0, 1, 0, 0, 0, -1, true);
        using var payload = CraftingCommandCodec.Encode(command);
        Assert.That(CraftingCommandCodec.TryDecode(payload, out var decoded), Is.True);
        Assert.That(decoded, Is.EqualTo(command));
        using var cancel = CraftingCommandCodec.Encode(command with { Action = CraftingAction.CancelRecipe, Quantity = 0 });
        Assert.That(CraftingCommandCodec.TryDecode(cancel, out _), Is.False);
        using var pickup = CraftingCommandCodec.Encode(command with { Action = CraftingAction.Pickup, Recipe = -1, SourceItem = 1 });
        Assert.That(CraftingCommandCodec.TryDecode(pickup, out _), Is.False);
        payload.RemoveAt(CraftingCommandCodec.CraftSubcomponents);
        Assert.That(CraftingCommandCodec.TryDecode(payload, out _), Is.False);
    }

    [TestCase(CraftingCommandCodec.Quantity, -1L)]
    [TestCase(CraftingCommandCodec.Quantity, 2147483648L)]
    [TestCase(CraftingCommandCodec.SourceItem, 1L)]
    [TestCase(CraftingCommandCodec.Recipe, -1L)]
    [TestCase(CraftingCommandCodec.Request, 0L)]
    [TestCase(CraftingCommandCodec.Action, 4L)]
    [TestCase(CraftingCommandCodec.Station, long.MaxValue)]
    [TestCase(CraftingCommandCodec.DestinationSlot, 4096L)]
    [TestCase(CraftingCommandCodec.CraftSubcomponents, 1L)]
    public void CommandCodecRejectsMalformedRequests(int field, long value)
    {
        var command = new CraftingCommand("epoch", 1, 1, 1, 1, CraftingAction.Enqueue, 1, 0, 0, 3, 0, 0, 0, -1, false);
        using var payload = CraftingCommandCodec.Encode(command);
        Assert.That(CraftingCommandCodec.TryDecode(payload, out var decoded), Is.True);
        Assert.That(decoded, Is.EqualTo(command));
        payload[field] = value;
        Assert.That(CraftingCommandCodec.TryDecode(payload, out _), Is.False);
    }

    private static void Deliver(NetworkManager network, Array payload) => typeof(NetworkManager)
        .GetMethod("HandleCrafting", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(network, [1, payload]);

    private static long Count(sMPGWM.Scripts.InventorySystem.InventorySnapshot inventory, string definition)
    {
        long count = 0;
        foreach (var item in inventory.Slots) if (item?.DefinitionId == definition) count += item.Count;
        return count;
    }

    internal sealed class Fixture : IDisposable
    {
        internal readonly TestSessionContext Context = new();
        internal NetworkManager Network => Context.GameSession.NetworkManager;
        internal readonly SpaceStationInstance Station;
        internal readonly CraftingRecipeDefinition Recipe;
        internal readonly int RecipeIndex;
        internal readonly CraftingQueueState Queue;
        internal long Tick;

        internal Fixture(string stationId = "refinery_station", string recipeId = "hydrogen_recipe")
        {
            var world = Context.GameWorld;
            world.EnrollPlayer(1, "test:crafting-host");
            world.ApproveSpawn(1, PlayerStartupData.Create());
            var player = world.Players[1];
            var ship = player.ControlledShip!;
            Station = null!;
            foreach (var station in world.SpaceStations)
                if (station.Definition.Id == stationId) { Station = station; break; }
            Assert.That(Station, Is.Not.Null);
            ship.GlobalPosition = Station.Position;
            Assert.That(Network.RequestStationPermission(Station.Id), Is.True);
            ship.GlobalPosition = Station.Position + Station.Definition.HubPoints[ship.Docking.HubIndex];
            Assert.That(Network.RequestStationLanding(), Is.True);
            Tick = ship.Docking.LandingStartTick + StationDockingRules.LandingDurationTicks;
            world.StepStationDocking(new(Tick));
            Recipe = GameplayDefinitions.Current.CraftingRecipes.GetById(recipeId);
            var recipes = GameplayDefinitions.Current.CraftingRecipes.All;
            for (var index = 0; index < recipes.Count; index++) if (recipes[index].Id == Recipe.Id) RecipeIndex = index;
            Assert.That(world.ItemStore.CreateItems(ship.InventoryController.ItemContainer, "mixed_gases", 10), Is.EqualTo(InventoryResult.Success));
            Network.OpenCrafting(Station.Id);
            Assert.That(Network.CurrentCrafting, Is.Not.Null);
            Assert.That(world.Crafting.TryGet(Station.Id, player.Account!.RuntimeId, out var queue), Is.True);
            Queue = queue;
        }

        internal CraftingCommand Command(long request, CraftingAction action, int quantity)
        {
            var player = Context.GameWorld.Players[1];
            var ship = player.ControlledShip!;
            return new(Network.SynchronizationCoordinator!.SessionWireIdentity, Network.GetNetworkEntityIndex(ship.EntityId),
                player.ControlGeneration, Network.CurrentCrafting!.Token, request, action, Station.Id,
                action is CraftingAction.Enqueue or CraftingAction.CancelRecipe ? RecipeIndex : -1, 0, quantity,
                player.Account!.Revision, ship.InventorySyncRevision, Queue.Revision, -1, false);
        }

        internal void Step() => Network.GameplaySimulation.Step(++Tick, _ => true, (_, _, _) => { });
        public void Dispose() => Context.Dispose();
    }
}
