using System.Reflection;
using Godot;
using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.WorldSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class CraftingStateReplicationTests
{
    [TestCase(-1L)]
    [TestCase(3L)]
    [TestCase(long.MaxValue)]
    public void AggregateRejectsUnknownCommandOutcome(long outcome)
    {
        using var fixture = new Fixture();
        using var state = fixture.State();
        state[CraftingStateCodec.Outcome] = outcome;
        Assert.That(CraftingStateCodec.TryDecode(state, out _, out _, out _, out _), Is.False);
    }

    [Test]
    public void CompletionDeltaContainsOnlyChangedSlotsAndQueueRowsAndRejectsWrongBaseline()
    {
        using var fixture = new Fixture();
        var cargo = fixture.SourcePlayer.InventoryController!.ItemContainer;
        for (var index = 0; index < 5; index++)
            Assert.That(fixture.Source.Crafting.Enqueue(fixture.Queue, cargo, fixture.Recipe, 1, 0), Is.EqualTo(CraftingResult.Success));
        var before = CraftingDeltaCodec.Capture(fixture.Queue, 1, 0);
        var tick = fixture.Queue.ActiveDeadlineTick;
        fixture.Source.Crafting.Advance(tick);
        var after = CraftingDeltaCodec.Capture(fixture.Queue, 1, tick);
        using var delta = CraftingDeltaCodec.Encode(before, after);
        using var values = delta[CraftingDeltaCodec.SlotValues].AsGodotArray();
        using var rows = delta[CraftingDeltaCodec.QueueRows].AsGodotArray();
        Assert.That(values.Count, Is.EqualTo(1));
        Assert.That(rows.Count, Is.Zero);
        Assert.That(CraftingDeltaCodec.TryDecode(delta, before, out var decoded, out _), Is.True);
        Assert.That(decoded!.Queue, Is.EqualTo(after.Queue));
        Assert.That(decoded.InventorySnapshot.Slots, Is.EqualTo(after.InventorySnapshot.Slots));
        Assert.That(before.InventorySnapshot.Occupied, Is.Empty);
        Assert.That(CraftingDeltaCodec.TryDecode(delta, after, out _, out _), Is.False);
        delta[CraftingDeltaCodec.CollectionRevision] = before.InventorySnapshot.Revision;
        Assert.That(CraftingDeltaCodec.TryDecode(delta, before, out _, out _), Is.False);
    }

    [Test]
    public void ConsecutiveDeltasWhilePendingUseReceivedBaselineAndFlushLatestView()
    {
        using var fixture = new Fixture();
        Assert.That(fixture.Source.Crafting.Enqueue(fixture.Queue, fixture.SourcePlayer.InventoryController!.ItemContainer,
            fixture.Recipe, 3, 0), Is.EqualTo(CraftingResult.Success));
        using var terminal = fixture.State();
        using (var initialState = terminal.Duplicate(true)) fixture.Apply(initialState);
        var initial = fixture.Network.CurrentCrafting!;
        typeof(NetworkManager).GetField("_pendingCrafting", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(fixture.Network, 7L);
        var baseline = CraftingDeltaCodec.Capture(fixture.Queue, 1, 0);
        for (var index = 0; index < 2; index++)
        {
            var tick = fixture.Queue.ActiveDeadlineTick;
            fixture.Source.Crafting.Advance(tick);
            var next = CraftingDeltaCodec.Capture(fixture.Queue, 1, tick);
            using var delta = CraftingDeltaCodec.Encode(baseline, next);
            typeof(NetworkManager).GetMethod("ApplyCraftingView", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(fixture.Network, [1L, delta]);
            baseline = next;
            Assert.That(fixture.Network.CurrentCrafting, Is.SameAs(initial));
        }
        typeof(NetworkManager).GetMethod("ApplyCraftingState", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(fixture.Network, [7L, "", terminal, false]);
        Assert.That(fixture.Network.CurrentCrafting!.TotalExecutions, Is.EqualTo(1));
        Assert.That(fixture.Network.CurrentCrafting.InventorySnapshot.Occupied[0].Entity.Count,
            Is.EqualTo(2 * fixture.Recipe.Output.Quantity));
        var finalTick = fixture.Queue.ActiveDeadlineTick;
        fixture.Source.Crafting.Advance(finalTick);
        using var finalDelta = CraftingDeltaCodec.Encode(baseline, CraftingDeltaCodec.Capture(fixture.Queue, 1, finalTick));
        typeof(NetworkManager).GetMethod("ApplyCraftingView", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(fixture.Network, [1L, finalDelta]);
        Assert.That(fixture.Network.CurrentCrafting.TotalExecutions, Is.Zero);
    }

    [Test]
    public void DeltaRejectsOutOfRangeSlotAndInvalidQueueSplice()
    {
        using var fixture = new Fixture();
        var before = CraftingDeltaCodec.Capture(fixture.Queue, 1, 0);
        fixture.Source.ItemStore.CreateItems(fixture.Queue.Collection.ItemContainer, "hydrogen", 1);
        fixture.Queue.Revision++;
        var after = CraftingDeltaCodec.Capture(fixture.Queue, 1, 1);
        using var delta = CraftingDeltaCodec.Encode(before, after);
        using var indices = delta[CraftingDeltaCodec.SlotIndices].AsGodotArray();
        indices[0] = after.InventorySnapshot.Capacity;
        Assert.That(CraftingDeltaCodec.TryDecode(delta, before, out _, out _), Is.False);
        indices[0] = 0;
        delta[CraftingDeltaCodec.QueueSuffix] = 1;
        Assert.That(CraftingDeltaCodec.TryDecode(delta, before, out _, out _), Is.False);
    }

    [Test]
    public void ConfirmedInventoryWalletAndQueueAreInstalledTogetherAndOldStateIsIgnored()
    {
        using var fixture = new Fixture();
        using var baseline = fixture.State();
        fixture.Apply(baseline);
        var observed = 0;
        fixture.TargetPlayer.InventoryController!.Changed += _ =>
        {
            observed++;
            Assert.That(fixture.TargetPlayer.Account!.Balance, Is.EqualTo(1000 - 2 * fixture.Recipe.CraftingFee));
            Assert.That(fixture.Network.CurrentCrafting!.TotalExecutions, Is.EqualTo(2));
        };
        Assert.That(fixture.Source.Crafting.Enqueue(fixture.Queue, fixture.SourcePlayer.InventoryController!.ItemContainer,
            fixture.Recipe, 2, 0), Is.EqualTo(CraftingResult.Success));
        using (var state = fixture.State()) fixture.Apply(state);
        Assert.That(observed, Is.GreaterThan(0));
        fixture.Apply(baseline);
        Assert.That(fixture.Network.CurrentCrafting!.TotalExecutions, Is.EqualTo(2));
        Assert.That(fixture.TargetPlayer.Account!.Balance, Is.EqualTo(1000 - 2 * fixture.Recipe.CraftingFee));
    }

    [Test]
    public void DuplicateItemOwnershipAndMalformedDefinitionsRejectWholeAggregate()
    {
        using var fixture = new Fixture();
        fixture.Source.ItemStore.CreateItems(fixture.Queue.Collection.ItemContainer, "vulcan_mk1", 1);
        using (var state = fixture.State()) fixture.Apply(state);
        var baseline = fixture.Network.CurrentCrafting;
        using (var duplicate = fixture.State())
        {
            using var view = duplicate[CraftingStateCodec.View].AsGodotArray();
            using var slots = view[CraftingStateCodec.Slots].AsGodotArray();
            using var item = slots[0].AsGodotArray();
            item[0] = (long)fixture.SourcePlayer.InventoryController!.InventorySnapshot.Occupied[0].Entity.Id.Value;
            Assert.That(CraftingStateCodec.TryDecode(duplicate, out _, out _, out _, out _), Is.False);
            fixture.Apply(duplicate);
        }
        using (var malformed = fixture.State())
        {
            using var view = malformed[CraftingStateCodec.View].AsGodotArray();
            using var slots = view[CraftingStateCodec.Slots].AsGodotArray();
            using var item = slots[0].AsGodotArray();
            item[1] = int.MaxValue;
            Assert.That(CraftingStateCodec.TryDecode(malformed, out _, out _, out _, out _), Is.False);
            fixture.Apply(malformed);
        }
        Assert.That(fixture.Network.CurrentCrafting, Is.SameAs(baseline));
        Assert.That(fixture.TargetPlayer.Account!.Balance, Is.EqualTo(1000));
    }

    [Test]
    public void QueueRevisionDoesNotPermitCollectionMutationWithoutItsOwnRevision()
    {
        using var fixture = new Fixture();
        fixture.Source.ItemStore.CreateItems(fixture.Queue.Collection.ItemContainer, "hydrogen", 3);
        using (var state = fixture.State()) fixture.Apply(state);
        var previous = fixture.Network.CurrentCrafting;
        using var changed = fixture.State();
        using var view = changed[CraftingStateCodec.View].AsGodotArray();
        view[CraftingStateCodec.Revision] = 1L;
        using var slots = view[CraftingStateCodec.Slots].AsGodotArray();
        using var item = slots[0].AsGodotArray();
        item[2] = 2;
        fixture.Apply(changed);
        Assert.That(fixture.Network.CurrentCrafting, Is.SameAs(previous));
    }

    [Test]
    public void StoredWeaponStateRoundTripsAndCannotChangeAtSameCollectionRevision()
    {
        using var fixture = new Fixture();
        fixture.Source.ItemStore.CreateItems(fixture.Queue.Collection.ItemContainer, "vulcan_mk1", 1);
        var weapon = fixture.Queue.Collection.InventorySnapshot.Occupied[0].Entity;
        Assert.That(weapon.WeaponRuntimeState!.TryAccept(1, 1, true), Is.True);
        using (var state = fixture.State()) fixture.Apply(state);
        var stored = fixture.Network.CurrentCrafting!.InventorySnapshot.Occupied[0].Entity;
        Assert.That(stored.Id, Is.EqualTo(weapon.Id));
        Assert.That(stored.WeaponRuntimeState!.Rounds, Is.EqualTo(weapon.WeaponRuntimeState.Rounds));
        var previous = fixture.Network.CurrentCrafting;
        using var altered = fixture.State();
        using var view = altered[CraftingStateCodec.View].AsGodotArray();
        view[CraftingStateCodec.Revision] = 1L;
        using var slots = view[CraftingStateCodec.Slots].AsGodotArray();
        using var item = slots[0].AsGodotArray();
        item[7] = weapon.WeaponRuntimeState.Rounds - 1;
        fixture.Apply(altered);
        Assert.That(fixture.Network.CurrentCrafting, Is.SameAs(previous));
    }

    [Test]
    public void ObserverDefersUntilTerminalAggregateAndDoesNotMutateCargoOrWallet()
    {
        using var fixture = new Fixture();
        Assert.That(fixture.Source.Crafting.Enqueue(fixture.Queue, fixture.SourcePlayer.InventoryController!.ItemContainer,
            fixture.Recipe, 1, 0), Is.EqualTo(CraftingResult.Success));
        using (var baseline = fixture.State()) fixture.Apply(baseline);
        var previous = fixture.Network.CurrentCrafting;
        var cargo = fixture.TargetPlayer.InventoryController!.InventorySnapshot;
        var balance = fixture.TargetPlayer.Account!.Balance;
        typeof(NetworkManager).GetField("_pendingCrafting", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(fixture.Network, 7L);
        var tick = fixture.Queue.ActiveDeadlineTick;
        fixture.Source.Crafting.Advance(tick);
        using (var observer = CraftingDeltaCodec.Encode(previous!, CraftingDeltaCodec.Capture(fixture.Queue, 1, tick)))
        {
            Assert.That(observer.Count, Is.EqualTo(CraftingDeltaCodec.Count));
            typeof(NetworkManager).GetMethod("ApplyCraftingView", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(fixture.Network, [1L, observer]);
        }
        Assert.That(fixture.Network.CurrentCrafting, Is.SameAs(previous));
        Assert.That(fixture.TargetPlayer.InventoryController.InventorySnapshot, Is.SameAs(cargo));
        using (var terminal = fixture.State())
            typeof(NetworkManager).GetMethod("ApplyCraftingState", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(fixture.Network, [7L, "", terminal, false]);
        Assert.That(fixture.Network.CraftingPending, Is.False);
        Assert.That(fixture.Network.CurrentCrafting!.TotalExecutions, Is.Zero);
        Assert.That(fixture.Network.CurrentCrafting.InventorySnapshot.Occupied.Count, Is.EqualTo(1));
        Assert.That(fixture.TargetPlayer.InventoryController.InventorySnapshot.Revision, Is.EqualTo(cargo.Revision));
        Assert.That(fixture.TargetPlayer.InventoryController.InventorySnapshot.Slots, Is.EqualTo(cargo.Slots));
        Assert.That(fixture.TargetPlayer.Account.Balance, Is.EqualTo(balance));
    }

    [Test]
    public void ObserverRejectsDuplicateOwnershipAndStaleOpenGeneration()
    {
        using var fixture = new Fixture();
        using (var baseline = fixture.State()) fixture.Apply(baseline);
        var previous = fixture.Network.CurrentCrafting;
        fixture.Source.ItemStore.CreateItems(fixture.Queue.Collection.ItemContainer, "hydrogen", 1);
        fixture.Queue.Revision++;
        using var observer = CraftingDeltaCodec.Encode(previous!, CraftingDeltaCodec.Capture(fixture.Queue, 1, 1));
        var apply = typeof(NetworkManager).GetMethod("ApplyCraftingView", BindingFlags.Instance | BindingFlags.NonPublic)!;
        apply.Invoke(fixture.Network, [2L, observer]);
        Assert.That(fixture.Network.CurrentCrafting, Is.SameAs(previous));
        using var slots = observer[CraftingDeltaCodec.SlotValues].AsGodotArray();
        using var item = slots[0].AsGodotArray();
        item[0] = (long)fixture.TargetPlayer.InventoryController!.InventorySnapshot.Occupied[0].Entity.Id.Value;
        apply.Invoke(fixture.Network, [1L, observer]);
        Assert.That(fixture.Network.CurrentCrafting, Is.SameAs(previous));
    }

    [Test]
    public void QueueRowsPreserveExecutionOrderAndCannotChangeWithoutRevision()
    {
        using var fixture = new Fixture();
        var recipes = GameplayDefinitions.Current.CraftingRecipes;
        var oxygen = recipes.GetById("oxygen_recipe");
        var cargo = fixture.SourcePlayer.InventoryController!.ItemContainer;
        Assert.That(fixture.Source.Crafting.Enqueue(fixture.Queue, cargo, fixture.Recipe, 2, 0), Is.EqualTo(CraftingResult.Success));
        Assert.That(fixture.Source.Crafting.Enqueue(fixture.Queue, cargo, oxygen, 1, 0), Is.EqualTo(CraftingResult.Success));
        using (var state = fixture.State()) fixture.Apply(state);
        var previous = fixture.Network.CurrentCrafting!;
        Assert.That(previous.Queue.Length, Is.EqualTo(2));
        var hydrogenIndex = recipes.GetIndexById(fixture.Recipe.Id);
        var oxygenIndex = recipes.GetIndexById(oxygen.Id);
        Assert.That(previous.Queue[0], Is.EqualTo(new CraftingQueueEntry(hydrogenIndex, hydrogenIndex, 2)));
        Assert.That(previous.Queue[1], Is.EqualTo(new CraftingQueueEntry(oxygenIndex, oxygenIndex, 1)));
        using var altered = fixture.State();
        using var view = altered[CraftingStateCodec.View].AsGodotArray();
        using var queue = view[CraftingStateCodec.Queue].AsGodotArray();
        using var entry = queue[1].AsGodotArray();
        entry[CraftingStateCodec.QueueRequestedRecipe] = hydrogenIndex;
        Assert.That(CraftingStateCodec.TryDecode(altered, out _, out _, out _, out _), Is.True);
        fixture.Apply(altered);
        Assert.That(fixture.Network.CurrentCrafting, Is.SameAs(previous));
    }

    [TestCase(CraftingStateCodec.QueueRecipe, -1L)]
    [TestCase(CraftingStateCodec.QueueRecipe, int.MaxValue)]
    [TestCase(CraftingStateCodec.QueueRequestedRecipe, -1L)]
    [TestCase(CraftingStateCodec.QueueRequestedRecipe, int.MaxValue)]
    [TestCase(CraftingStateCodec.QueueRemaining, 0L)]
    [TestCase(CraftingStateCodec.QueueRemaining, 3L)]
    [TestCase(CraftingStateCodec.QueueRemaining, 4097L)]
    public void QueueCodecRejectsMalformedRecipesCountsAndTotals(int field, long value)
    {
        using var fixture = new Fixture();
        Assert.That(fixture.Source.Crafting.Enqueue(fixture.Queue, fixture.SourcePlayer.InventoryController!.ItemContainer,
            fixture.Recipe, 2, 0), Is.EqualTo(CraftingResult.Success));
        using var state = fixture.State();
        using var view = state[CraftingStateCodec.View].AsGodotArray();
        using var queue = view[CraftingStateCodec.Queue].AsGodotArray();
        using var entry = queue[0].AsGodotArray();
        entry[field] = value;
        Assert.That(CraftingStateCodec.TryDecode(state, out _, out _, out _, out _), Is.False);
    }

    [Test]
    public void QueueCodecRejectsActiveMismatchAndMissingEntries()
    {
        using var fixture = new Fixture();
        Assert.That(fixture.Source.Crafting.Enqueue(fixture.Queue, fixture.SourcePlayer.InventoryController!.ItemContainer,
            fixture.Recipe, 2, 0), Is.EqualTo(CraftingResult.Success));
        using var state = fixture.State();
        using var view = state[CraftingStateCodec.View].AsGodotArray();
        using var queue = view[CraftingStateCodec.Queue].AsGodotArray();
        using var entry = queue[0].AsGodotArray();
        entry[CraftingStateCodec.QueueRecipe] = GameplayDefinitions.Current.CraftingRecipes.GetIndexById("oxygen_recipe");
        Assert.That(CraftingStateCodec.TryDecode(state, out _, out _, out _, out _), Is.False);
        queue.Clear();
        Assert.That(CraftingStateCodec.TryDecode(state, out _, out _, out _, out _), Is.False);
    }

    internal sealed class Fixture : IDisposable
    {
        internal readonly GameWorld Source = new() { AuthoritativeItems = true };
        internal readonly GameWorld Target = new();
        internal readonly NetworkManager Network;
        internal readonly CraftingQueueState Queue;
        internal readonly CraftingRecipeDefinition Recipe;
        internal PlayerSession SourcePlayer => Source.Players[2];
        internal PlayerSession TargetPlayer => Target.Players[2];

        internal Fixture()
        {
            var spawn = new ShipSpawnRecord(2, Guid.NewGuid().ToString("N"), "fighter", Vector2.Zero, 0, Vector2.Zero);
            Source.Spawn(spawn); Target.Spawn(spawn); Target.BindLocalPeer(2);
            SourcePlayer.Account = new CurrencyAccount(1, 1000);
            TargetPlayer.Account = new CurrencyAccount(1, 1000);
            var station = new SpaceStationInstance(1, 0, 0, Vector2.Zero,
                GameplayDefinitions.Current.SpaceStations.GetById("refinery_station"), 0);
            TargetPlayer.ControlledShip!.InstallDockingState(new StationDockingState(1, 1, 1, 0,
                StationDockingPhase.Docked, 3000, 0, Vector2.Zero, TargetPlayer.ControlGeneration), station);
            Network = new NetworkManager { GameWorld = Target };
            ((SessionEntityRegistry)typeof(NetworkManager).GetField("_entityRegistry",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Network)!).Register(1, spawn.EntityId);
            typeof(NetworkManager).GetField("_craftingOpenStation", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Network, 1L);
            typeof(NetworkManager).GetField("_craftingOpenGeneration", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Network, 1L);
            Queue = Source.Crafting.GetOrCreate(1, SourcePlayer.Account);
            Recipe = GameplayDefinitions.Current.CraftingRecipes.GetById("hydrogen_recipe");
            Assert.That(Source.ItemStore.CreateItems(SourcePlayer.InventoryController!.ItemContainer, "mixed_gases", 5), Is.EqualTo(InventoryResult.Success));
        }

        internal Array State()
        {
            using var items = StationItemCodec.EncodeItems(SourcePlayer, 1);
            return CraftingStateCodec.Encode(Queue, 1, 0, SourcePlayer.Account!, items, 1);
        }

        internal void Apply(Array state) => typeof(NetworkManager).GetMethod("ApplyCraftingState",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Network, [0L, "", state, false]);

        public void Dispose()
        {
            Network.Free(); Source.Clear(); Target.Clear(); Source.Free(); Target.Free();
        }
    }
}
