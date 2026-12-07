using System.Reflection;
using Godot;
using sMPGWM.Scripts.NetworkSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class CraftingSessionSafetyTests
{
    [Test]
    public void DelayedViewsAndUnavailableRepliesCannotReplaceANewerOpen()
    {
        using var fixture = new CraftingCommandTests.Fixture();
        var network = fixture.Network;
        var firstGeneration = Field<long>(network, "_craftingOpenGeneration");
        using var oldView = State(fixture, firstGeneration, true);
        using var unavailable = State(fixture, firstGeneration, false);
        network.CloseCrafting();
        network.OpenCrafting(fixture.Station.Id);
        var current = network.CurrentCrafting;
        Apply(network, unavailable);
        Apply(network, oldView);
        Assert.That(network.CurrentCrafting, Is.SameAs(current));

        using var delayedSecondOpen = State(fixture, Field<long>(network, "_craftingOpenGeneration"), true);
        network.CloseCrafting();
        network.CraftingStateSender = (_, _, _, _) => Error.Ok;
        network.OpenCrafting(fixture.Station.Id);
        Assert.That(network.CurrentCrafting, Is.Null);
        Apply(network, delayedSecondOpen);
        Assert.That(network.CurrentCrafting, Is.Null);
        Assert.That(network.CraftingFeedback, Is.EqualTo("Loading production..."));
        network.CraftingStateSender = null;
        OpenAgain(fixture, Field<long>(network, "_craftingOpenGeneration"));
        Assert.That(network.CurrentCrafting, Is.Not.Null);
    }

    [Test]
    public void LateCloseAndRepeatedOpenDoNotInvalidateCurrentSession()
    {
        using var fixture = new CraftingCommandTests.Fixture();
        var network = fixture.Network;
        var oldGeneration = Field<long>(network, "_craftingOpenGeneration");
        network.CloseCrafting();
        network.OpenCrafting(fixture.Station.Id);
        var generation = Field<long>(network, "_craftingOpenGeneration");
        var token = network.CurrentCrafting!.Token;
        Invoke(network, "CloseCraftingFor", 1, oldGeneration);
        OpenAgain(fixture, oldGeneration);
        OpenAgain(fixture, generation);
        Assert.That(network.CurrentCrafting!.Token, Is.EqualTo(token));
        Assert.That(network.RequestCraft(fixture.RecipeIndex, 1), Is.True);
        fixture.Step();
        Assert.That(fixture.Queue.TotalExecutions, Is.EqualTo(1));
        Assert.That(network.CraftingPending, Is.False);
    }

    [Test]
    public void DisconnectedPeerCallbackCannotCompleteAReusedRequestIdentity()
    {
        using var fixture = new CraftingCommandTests.Fixture();
        var network = fixture.Network;
        var balance = fixture.Context.GameWorld.Players[1].Account!.Balance;
        Assert.That(network.RequestCraft(fixture.RecipeIndex, 2), Is.True);
        Invoke(network, "RemoveCraftingPeer", 1);
        SetField(network, "_pendingCrafting", 0L);
        SetField(network, "_nextCraftingRequest", 0L);
        network.OpenCrafting(fixture.Station.Id);
        Assert.That(network.RequestCraft(fixture.RecipeIndex, 3), Is.True);
        var notifications = 0;
        network.CraftingChanged += () => notifications++;
        fixture.Step();
        Assert.That(notifications, Is.EqualTo(1));
        Assert.That(fixture.Queue.TotalExecutions, Is.EqualTo(3));
        Assert.That(fixture.Context.GameWorld.Players[1].Account!.Balance,
            Is.EqualTo(balance - 3 * fixture.Recipe.CraftingFee));
        Assert.That(network.CraftingPending, Is.False);
    }

    [Test]
    public void FailedTerminalDeliveryCanRetryWithoutChargingOrEnqueuingTwice()
    {
        using var fixture = new CraftingCommandTests.Fixture();
        var network = fixture.Network;
        var balance = fixture.Context.GameWorld.Players[1].Account!.Balance;
        var deliveries = 0;
        network.CraftingStateSender = (_, _, _, _) => { deliveries++; return Error.Failed; };
        Assert.That(network.RequestCraft(fixture.RecipeIndex, 2), Is.True);
        fixture.Step();
        Assert.That(deliveries, Is.EqualTo(1));
        Assert.That(network.CraftingPending, Is.True);
        Assert.That(fixture.Queue.TotalExecutions, Is.EqualTo(2));
        var command = Field<CraftingCommand>(network, "_pendingCraftingCommand");
        using var retry = CraftingCommandCodec.Encode(command);
        network.CraftingStateSender = null;
        Invoke(network, "HandleCrafting", 1, retry);
        Assert.That(network.CraftingPending, Is.False);
        Assert.That(fixture.Queue.TotalExecutions, Is.EqualTo(2));
        Assert.That(fixture.Context.GameWorld.Players[1].Account!.Balance,
            Is.EqualTo(balance - 2 * fixture.Recipe.CraftingFee));
    }

    [Test]
    public void TerminalReplyAfterClosingClearsPendingWithoutReopeningTheView()
    {
        using var fixture = new CraftingCommandTests.Fixture();
        var network = fixture.Network;
        Array? delayed = null;
        long request = 0;
        network.CraftingStateSender = (_, pending, _, state) =>
        {
            request = pending;
            delayed = state.Duplicate(true);
            return Error.Ok;
        };
        Assert.That(network.RequestCraft(fixture.RecipeIndex, 2), Is.True);
        fixture.Step();
        network.CloseCrafting();
        Assert.That(network.CraftingPending, Is.True);
        try { Apply(network, delayed!, request); }
        finally { delayed?.Dispose(); }
        Assert.That(network.CraftingPending, Is.False);
        Assert.That(network.CurrentCrafting, Is.Null);
        Assert.That(fixture.Queue.TotalExecutions, Is.EqualTo(2));
    }

    private static Array State(CraftingCommandTests.Fixture fixture, long generation, bool includeView)
    {
        var player = fixture.Context.GameWorld.Players[1];
        using var items = StationItemCodec.EncodeItems(player, fixture.Network.GetNetworkEntityIndex(player.ControlledShip!.EntityId));
        return CraftingStateCodec.Encode(includeView ? fixture.Queue : null, fixture.Network.CurrentCrafting?.Token ?? 0,
            fixture.Tick, player.Account!, items, generation);
    }

    private static void OpenAgain(CraftingCommandTests.Fixture fixture, long generation)
    {
        var player = fixture.Context.GameWorld.Players[1];
        Invoke(fixture.Network, "OpenCraftingFor", 1, fixture.Network.SynchronizationCoordinator!.SessionWireIdentity,
            fixture.Network.GetNetworkEntityIndex(player.ControlledShip!.EntityId), player.ControlGeneration, fixture.Station.Id, generation);
    }

    private static void Apply(NetworkManager network, Array state, long request = 0) =>
        Invoke(network, "ApplyCraftingState", request, "", state, true);

    private static T Field<T>(NetworkManager network, string name) =>
        (T)typeof(NetworkManager).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(network)!;

    private static void SetField(NetworkManager network, string name, object value) =>
        typeof(NetworkManager).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(network, value);

    private static void Invoke(NetworkManager network, string method, params object[] arguments) =>
        typeof(NetworkManager).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(network, arguments);
}
