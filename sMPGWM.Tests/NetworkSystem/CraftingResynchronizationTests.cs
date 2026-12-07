using System.Reflection;
using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.NetworkSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class CraftingResynchronizationTests
{
    [TestCase(CraftingDeltaCodec.BaseRevision)]
    [TestCase(CraftingDeltaCodec.BaseCollectionRevision)]
    public void MismatchedDeltaRequestsFullStateAndFollowingDeltaUsesResetBaseline(int mismatchedField)
    {
        using var fixture = new CraftingCommandTests.Fixture();
        var network = fixture.Network;
        var original = network.CurrentCrafting!;
        var player = fixture.Context.GameWorld.Players[1];
        Assert.That(fixture.Context.GameWorld.Crafting.Enqueue(fixture.Queue,
            player.InventoryController!.ItemContainer, fixture.Recipe, 2, fixture.Tick), Is.EqualTo(CraftingResult.Success));
        Assert.That(network.CurrentCrafting, Is.SameAs(original));
        var queued = CraftingDeltaCodec.Capture(fixture.Queue, original.Token, original.Tick);
        using var mismatched = CraftingDeltaCodec.Encode(original, queued);
        mismatched[mismatchedField] = mismatched[mismatchedField].AsInt64() + 1;

        var notifications = 0;
        network.CraftingChanged += () => notifications++;
        ApplyDelta(network, mismatched);

        var resynchronized = network.CurrentCrafting!;
        Assert.That(resynchronized.Revision, Is.EqualTo(fixture.Queue.Revision));
        Assert.That(resynchronized.TotalExecutions, Is.EqualTo(2));
        Assert.That(resynchronized.Queue, Is.EqualTo(queued.Queue));
        Assert.That(ReceivedView(network), Is.SameAs(resynchronized));
        Assert.That(ResyncPending(network), Is.False);
        Assert.That(notifications, Is.EqualTo(1), "A mismatched baseline must deliver a full resynchronization.");

        var tick = fixture.Queue.ActiveDeadlineTick;
        fixture.Context.GameWorld.Crafting.Advance(tick);
        var completed = CraftingDeltaCodec.Capture(fixture.Queue, original.Token, tick);
        using var following = CraftingDeltaCodec.Encode(resynchronized, completed);
        ApplyDelta(network, following);

        Assert.That(network.CurrentCrafting!.Revision, Is.EqualTo(completed.Revision));
        Assert.That(network.CurrentCrafting.TotalExecutions, Is.EqualTo(1));
        Assert.That(network.CurrentCrafting.InventorySnapshot.Occupied[0].Entity.Count,
            Is.EqualTo(fixture.Recipe.Output.Quantity));
        Assert.That(ReceivedView(network), Is.SameAs(network.CurrentCrafting));
        Assert.That(ResyncPending(network), Is.False);
        Assert.That(notifications, Is.EqualTo(2), "The next valid delta must apply after resetting the baseline.");
    }

    private static void ApplyDelta(NetworkManager network, Array delta)
    {
        var generation = (long)typeof(NetworkManager).GetField("_craftingOpenGeneration",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(network)!;
        typeof(NetworkManager).GetMethod("ApplyCraftingView", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(network, [generation, delta]);
    }

    private static CraftingView? ReceivedView(NetworkManager network) =>
        (CraftingView?)typeof(NetworkManager).GetField("_craftingReceivedView",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(network);

    private static bool ResyncPending(NetworkManager network) =>
        (bool)typeof(NetworkManager).GetField("_craftingResyncPending",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(network)!;
}
