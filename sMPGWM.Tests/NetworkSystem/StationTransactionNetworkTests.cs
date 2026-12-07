using System.Reflection;
using Godot;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.NetworkSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class StationTransactionNetworkTests
{
    [TestCase(true)]
    [TestCase(false)]
    public void TradingAndCraftingShareArrivalOrderAndRejectTheLaterStaleRequest(bool tradingFirst)
    {
        using var fixture = new Fixture();
        var stock = fixture.Trader.Stock[0];
        if (tradingFirst) { fixture.Purchase(); fixture.Craft(); }
        else { fixture.Craft(); fixture.Purchase(); }
        fixture.Crafting.Step();
        Assert.That(fixture.Trader.Stock[0], Is.EqualTo(stock - (tradingFirst ? 1 : 0)));
        Assert.That(fixture.Crafting.Queue.TotalExecutions, Is.EqualTo(tradingFirst ? 0 : 1));
        Assert.That(fixture.Network.TradePending, Is.False);
        Assert.That(fixture.Network.CraftingPending, Is.False);
        Assert.That(fixture.Crafting.Context.Failures, Is.Empty);
    }

    [Test]
    public void TradingIgnoresDisconnectedQueuedWorkAndReusedRequestIdentities()
    {
        using var fixture = new Fixture();
        var stock = fixture.Trader.Stock[0];
        fixture.Purchase();
        Invoke(fixture.Network, "RemoveEconomyPeer", 1);
        Set(fixture.Network, "_pendingTrade", 0L);
        Set(fixture.Network, "_nextTradeRequest", 0L);
        fixture.Network.OpenTrading(fixture.Crafting.Station.Id);
        fixture.Purchase();
        var completions = 0;
        fixture.Network.TradingChanged += () => completions++;
        fixture.Crafting.Step();
        Assert.That(fixture.Trader.Stock[0], Is.EqualTo(stock - 1));
        Assert.That(completions, Is.EqualTo(1));
        Assert.That(fixture.Network.TradePending, Is.False);
    }

    [Test]
    public void TradingLateCloseAndRepeatedOpenPreserveCurrentSession()
    {
        using var fixture = new Fixture();
        var network = fixture.Network;
        var old = Field<long>(network, "_tradingOpenGeneration");
        network.CloseTrading();
        network.OpenTrading(fixture.Crafting.Station.Id);
        var current = Field<long>(network, "_tradingOpenGeneration");
        var token = network.CurrentTrader!.Token;
        Invoke(network, "CloseTradingFor", 1, old);
        var player = fixture.Crafting.Context.GameWorld.Players[1];
        foreach (var generation in new[] { old, current })
            Invoke(network, "OpenTradingFor", 1, network.SynchronizationCoordinator!.SessionWireIdentity,
                network.GetNetworkEntityIndex(player.ControlledShip!.EntityId), player.ControlGeneration,
                fixture.Crafting.Station.Id, generation);
        Assert.That(network.CurrentTrader!.Token, Is.EqualTo(token));
        fixture.Purchase();
        fixture.Crafting.Step();
        Assert.That(network.TradeFeedback, Is.EqualTo("Trade completed."));
    }

    [Test]
    public void TradingFailedDeliveryCanReplayAndClosedViewDoesNotReopen()
    {
        using var fixture = new Fixture();
        var stock = fixture.Trader.Stock[0];
        fixture.Network.TradingStateSender = (_, _, _, _) => Error.Failed;
        fixture.Purchase();
        fixture.Crafting.Step();
        Assert.That(fixture.Network.TradePending, Is.True);
        Assert.That(fixture.Trader.Stock[0], Is.EqualTo(stock - 1));
        var command = Field<TradeCommand>(fixture.Network, "_pendingTradeCommand");
        Array? delayed = null;
        fixture.Network.TradingStateSender = (_, _, _, state) => { delayed = state.Duplicate(true); return Error.Ok; };
        using (var retry = TradeCommandCodec.Encode(command)) Invoke(fixture.Network, "HandleTrade", 1, retry);
        fixture.Network.CloseTrading();
        try { Invoke(fixture.Network, "ApplyTradingState", command.Request, "Trade completed.", delayed!, true); }
        finally { delayed?.Dispose(); }
        Assert.That(fixture.Network.TradePending, Is.False);
        Assert.That(fixture.Network.CurrentTrader, Is.Null);
        Assert.That(fixture.Trader.Stock[0], Is.EqualTo(stock - 1));
    }

    [Test]
    public void TradingDelayedOpenCannotReplaceANewerOpen()
    {
        using var fixture = new Fixture();
        Array? delayed = null;
        fixture.Network.TradingStateSender = (_, _, _, state) => { delayed = state.Duplicate(true); return Error.Ok; };
        fixture.Network.OpenTrading(fixture.Crafting.Station.Id);
        fixture.Network.TradingStateSender = null;
        fixture.Network.OpenTrading(fixture.Crafting.Station.Id);
        var current = fixture.Network.CurrentTrader;
        try { Invoke(fixture.Network, "ApplyTradingState", 0L, "", delayed!, true); }
        finally { delayed?.Dispose(); }
        Assert.That(fixture.Network.CurrentTrader, Is.SameAs(current));
    }

    [Test]
    public void QueueOnlyCraftingUpdateAvoidsFullAggregateAndKeepsCargoSnapshot()
    {
        using var fixture = new CraftingCommandTests.Fixture();
        Assert.That(fixture.Network.RequestCraft(fixture.RecipeIndex, 1), Is.True);
        fixture.Step();
        var cargo = fixture.Context.GameWorld.Players[1].InventoryController!.InventorySnapshot;
        var aggregates = 0;
        fixture.Network.CraftingStateSender = (_, _, _, _) => { aggregates++; return Error.Ok; };
        fixture.Tick = fixture.Queue.ActiveDeadlineTick;
        fixture.Step();
        Invoke(fixture.Network, "PublishCrafting");
        Assert.That(aggregates, Is.Zero);
        Assert.That(fixture.Network.CurrentCrafting!.TotalExecutions, Is.Zero);
        Assert.That(fixture.Network.CurrentCrafting.InventorySnapshot.Occupied, Is.Not.Empty);
        Assert.That(fixture.Context.GameWorld.Players[1].InventoryController!.InventorySnapshot, Is.SameAs(cargo));
    }

    [Test]
    public void TradingCompletionPublishesDeferredCraftingViewExactlyOnce()
    {
        using var fixture = new Fixture();
        fixture.Craft();
        fixture.Crafting.Step();
        Array? terminal = null;
        long request = 0;
        fixture.Network.TradingStateSender = (_, pending, _, state) =>
        {
            request = pending;
            terminal = state.Duplicate(true);
            return Error.Ok;
        };
        fixture.Purchase();
        fixture.Crafting.Step();
        var previous = fixture.Network.CurrentCrafting;
        var deadline = fixture.Crafting.Queue.ActiveDeadlineTick;
        fixture.Crafting.Context.GameWorld.Crafting.Advance(deadline);
        using (var observer = CraftingDeltaCodec.Encode(previous!, CraftingDeltaCodec.Capture(fixture.Crafting.Queue, previous!.Token, deadline)))
            Invoke(fixture.Network, "ApplyCraftingView", Field<long>(fixture.Network, "_craftingOpenGeneration"), observer);
        Assert.That(fixture.Network.CurrentCrafting, Is.SameAs(previous));
        var notifications = 0;
        fixture.Network.CraftingChanged += () => notifications++;
        try { Invoke(fixture.Network, "ApplyTradingState", request, "Trade completed.", terminal!, true); }
        finally { terminal?.Dispose(); }
        Assert.That(fixture.Network.CurrentCrafting!.TotalExecutions, Is.Zero);
        Assert.That(notifications, Is.EqualTo(1));
    }

    [Test]
    public void CraftingCompletionPublishesDeferredTraderViewExactlyOnce()
    {
        using var fixture = new Fixture();
        Array? terminal = null;
        long request = 0;
        fixture.Network.CraftingStateSender = (_, pending, _, state) =>
        {
            request = pending;
            terminal = state.Duplicate(true);
            return Error.Ok;
        };
        fixture.Craft();
        fixture.Crafting.Step();
        var previous = fixture.Network.CurrentTrader;
        Assert.That(fixture.Crafting.Context.GameWorld.ItemStore.CreateItems(fixture.Trader.Inventory.ItemContainer,
            "mixed_gases", 1), Is.EqualTo(sMPGWM.Scripts.ItemSystem.InventoryResult.Success));
        using (var observer = TradeStateCodec.EncodeView(fixture.Trader, previous!.Token))
            Invoke(fixture.Network, "ApplyTraderView", observer);
        Assert.That(fixture.Network.CurrentTrader, Is.SameAs(previous));
        var tradingNotifications = 0;
        var craftingNotifications = 0;
        fixture.Network.TradingChanged += () => tradingNotifications++;
        fixture.Network.CraftingChanged += () => craftingNotifications++;
        try { Invoke(fixture.Network, "ApplyCraftingState", request, "Production queued.", terminal!, true); }
        finally { terminal?.Dispose(); }
        Assert.That(fixture.Network.CurrentTrader!.Revision, Is.EqualTo(fixture.Trader.Revision));
        Assert.That(tradingNotifications, Is.EqualTo(1));
        Assert.That(craftingNotifications, Is.EqualTo(1));
    }

    [Test]
    public void DisconnectDuringPublicationDropsRemainingCommandsWithoutInvalidatingTheDrain()
    {
        using var fixture = new Fixture();
        fixture.Purchase();
        fixture.Craft();
        fixture.Network.TradingChanged += () => fixture.Network.GameplaySimulation.RemovePeer(1);
        Assert.DoesNotThrow(fixture.Crafting.Step);
        Assert.That(fixture.Crafting.Queue.TotalExecutions, Is.Zero);
        Assert.That(fixture.Network.TradeFeedback, Is.EqualTo("Trade completed."));
    }

    [Test]
    public void TypedQueueHasBoundedCapacityAndDisconnectRemovesQueuedEntries()
    {
        using var fixture = new Fixture();
        var command = new TradeCommand();
        var history = new StationRequestHistory<TradeCommand>();
        var transaction = new PendingEconomyCommand(fixture.Network, 7, command, history);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < 32; index++)
            if (!fixture.Network.GameplaySimulation.QueueEconomyTransaction(transaction)) Assert.Fail("Queue rejected an available slot.");
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(allocated, Is.Zero, "Enqueue uses preallocated typed storage.");
        Assert.That(fixture.Network.GameplaySimulation.QueueEconomyTransaction(transaction), Is.False);
        fixture.Network.GameplaySimulation.RemovePeer(7);
        Assert.That(fixture.Network.GameplaySimulation.QueueEconomyTransaction(transaction), Is.True);
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly CraftingCommandTests.Fixture Crafting = new();
        internal NetworkManager Network => Crafting.Network;
        internal readonly TraderState Trader;
        private readonly int _resource;

        internal Fixture()
        {
            var definitions = GameplayDefinitions.Current.Items.All;
            for (var index = 0; index < definitions.Count; index++)
                if (definitions[index].Id == "mixed_gases") { _resource = index; break; }
            var world = Crafting.Context.GameWorld;
            Trader = new TraderState(world.ItemStore, Crafting.Station.Id, "test", [_resource], 10,
                new CurrencyAccount(123456, 100000), 10000, 10000);
            ((Dictionary<long, TraderState>)world.Traders).Add(Crafting.Station.Id, Trader);
            Network.OpenTrading(Crafting.Station.Id);
            Assert.That(Network.CurrentTrader, Is.Not.Null);
        }

        internal void Purchase() => Assert.That(Network.RequestTrade(_resource,
            Trader.Inventory.InventorySnapshot.Occupied[0].Entity.Id, 1, true), Is.True);
        internal void Craft() => Assert.That(Network.RequestCraft(Crafting.RecipeIndex, 1), Is.True);
        public void Dispose() => Crafting.Dispose();
    }

    private static T Field<T>(NetworkManager network, string name) =>
        (T)typeof(NetworkManager).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(network)!;
    private static void Set(NetworkManager network, string name, object value) =>
        typeof(NetworkManager).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(network, value);
    private static void Invoke(NetworkManager network, string method, params object[] arguments) =>
        typeof(NetworkManager).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(network, arguments);
}
