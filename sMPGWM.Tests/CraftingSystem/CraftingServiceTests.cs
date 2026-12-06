using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.CraftingSystem;

[TestFixture]
[Category("Godot")]
public sealed class CraftingServiceTests
{
    private ItemStore _store = null!;
    private ItemContainer _cargo = null!;
    private CurrencyAccount _account = null!;
    private CraftingService _service = null!;
    private CraftingQueueState _state = null!;
    private CraftingRecipeDefinition _recipe = null!;

    [SetUp]
    public void SetUp()
    {
        _store = new ItemStore();
        _cargo = _store.CreateContainer(4);
        _account = new CurrencyAccount(1, 1000);
        _service = new CraftingService(_store);
        _state = _service.GetOrCreate(10, _account);
        _recipe = GameplayDefinitions.Current.CraftingRecipes.GetById("hydrogen_recipe");
    }

    private long Duration => (long)Math.Ceiling(_recipe.ProductionTime * CraftingService.TicksPerSecond);

    private void Seed(string id, long amount, ItemContainer? container = null) =>
        Assert.That(_store.CreateItems(container ?? _cargo, id, amount), Is.EqualTo(InventoryResult.Success));

    private static long Count(ItemContainer container, string id)
    {
        long count = 0;
        foreach (var item in container.Entities) if (item?.DefinitionId == id) count += item.Count;
        return count;
    }

    private static ItemEntity Find(ItemContainer container, string id)
    {
        foreach (var item in container.Entities) if (item?.DefinitionId == id) return item;
        throw new AssertionException("Missing item " + id);
    }

    [Test]
    public void BatchReservesEverythingAndCompletesSequentiallyAtPhysicsTickDeadlines()
    {
        Seed("mixed_gases", 3);
        var observed = 0;
        _cargo.Changed += () =>
        {
            observed++;
            Assert.That(_state.TotalExecutions, Is.EqualTo(3));
            Assert.That(_account.Balance, Is.EqualTo(1000 - 3 * _recipe.CraftingFee));
            Assert.That(Count(_cargo, "mixed_gases"), Is.Zero);
        };
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 3, 10), Is.EqualTo(CraftingResult.Success));
        Assert.That(observed, Is.EqualTo(1));
        Assert.That(_state.ActiveDeadlineTick, Is.EqualTo(10 + Duration));
        Assert.That(_state.PendingExecutions, Is.EqualTo(2));
        _service.Advance(10 + Duration - 1);
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.Zero);
        _service.Advance(10 + Duration);
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(1));
        Assert.That(_state.TotalExecutions, Is.EqualTo(2));
        _service.Advance(10 + Duration * 3);
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(3));
        Assert.That(_state.TotalExecutions, Is.Zero);
        Assert.That(_state.ActiveRemainingTicks(10 + Duration * 3), Is.Zero);
    }

    [Test]
    public void CancelKeepsActiveExecutionAndRefundsOnlyUnstartedWork()
    {
        Seed("mixed_gases", 4);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 4, 0), Is.EqualTo(CraftingResult.Success));
        _service.Advance(Duration);
        var deadline = _state.ActiveDeadlineTick;
        Assert.That(_service.CancelPending(_state, _cargo), Is.EqualTo(CraftingResult.Success));
        Assert.That(_state.ActiveDeadlineTick, Is.EqualTo(deadline));
        Assert.That(_state.TotalExecutions, Is.EqualTo(1));
        Assert.That(_account.Balance, Is.EqualTo(1000 - 2 * _recipe.CraftingFee));
        Assert.That(Count(_cargo, "mixed_gases"), Is.EqualTo(2));
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(1));
        Assert.That(_service.CancelPending(_state, _cargo), Is.EqualTo(CraftingResult.NothingToCancel));
        _service.Advance(deadline);
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(2));
        Assert.That(_state.TotalExecutions, Is.Zero);
    }

    [Test]
    public void CancelReturnsWhatFitsAndStoresOverflowAlongsideOutput()
    {
        _cargo = _store.CreateContainer(1);
        Seed("mixed_gases", 4);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 4, 0), Is.EqualTo(CraftingResult.Success));
        Seed("mixed_gases", 49);
        _service.Advance(Duration);
        Assert.That(_service.CancelPending(_state, _cargo), Is.EqualTo(CraftingResult.Success));
        Assert.That(Count(_cargo, "mixed_gases"), Is.EqualTo(50));
        Assert.That(Count(_state.Collection.ItemContainer, "mixed_gases"), Is.EqualTo(1));
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(1));
        _service.Advance(Duration * 2);
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(2));
    }

    [Test]
    public void ArbitraryIngredientRefundPreservesWeaponIdentityAndRuntimeState()
    {
        Seed("mixed_gases", 1);
        Seed("vulcan_mk1", 2);
        var weapon = Find(_cargo, "vulcan_mk1");
        Assert.That(weapon.WeaponRuntimeState!.TryAccept(1, 1, true), Is.True);
        var rounds = weapon.WeaponRuntimeState.Rounds;
        var weaponRecipe = new CraftingRecipeDefinition("recycle", "Recycle", "Recycle weapon", "resource",
            new CraftingComponentDefinition("mixed_gases", 1), [new CraftingComponentDefinition("vulcan_mk1", 1)], 1, 10);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 1, 0), Is.EqualTo(CraftingResult.Success));
        Assert.That(_service.Enqueue(_state, _cargo, weaponRecipe, 2, 0), Is.EqualTo(CraftingResult.Success));
        Assert.That(Count(_cargo, "vulcan_mk1"), Is.Zero);
        Assert.That(_service.CancelPending(_state, _cargo), Is.EqualTo(CraftingResult.Success));
        Assert.That(Find(_cargo, "vulcan_mk1"), Is.SameAs(weapon));
        Assert.That(weapon.WeaponRuntimeState.Rounds, Is.EqualTo(rounds));
        Assert.That(_store.GetLocation(weapon.Id).ContainerId, Is.EqualTo(_cargo.Id));
        Assert.That(Count(_cargo, "vulcan_mk1"), Is.EqualTo(2));
    }

    [Test]
    public void ResourceOutputAndSelfInputTransformationWorks()
    {
        Seed("mixed_gases", 1);
        var recipe = new CraftingRecipeDefinition("enrichment", "Enrichment", "Enrichment", "resource",
            new CraftingComponentDefinition("mixed_gases", 3), [new CraftingComponentDefinition("mixed_gases", 1)], 1, 0);
        Assert.That(_service.Enqueue(_state, _cargo, recipe, 1, 0), Is.EqualTo(CraftingResult.Success));
        _service.Advance(CraftingService.TicksPerSecond);
        Assert.That(Count(_state.Collection.ItemContainer, "mixed_gases"), Is.EqualTo(3));
        Assert.That(_account.Balance, Is.EqualTo(1000));
    }

    [TestCase(1)]
    [TestCase(2)]
    public void FailedEnqueueInstallationRollsBackItemsCurrencyAndQueue(int stage)
    {
        Seed("mixed_gases", 3);
        var item = Find(_cargo, "mixed_gases");
        var cargoRevision = _cargo.Revision;
        _service.InstallationStage = step => { if (step == stage) throw new InvalidOperationException("Injected failure"); };
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 3, 0), Is.EqualTo(CraftingResult.InstallationFailed));
        Assert.That(_account.Balance, Is.EqualTo(1000));
        Assert.That(_account.Revision, Is.Zero);
        Assert.That(_cargo.Revision, Is.EqualTo(cargoRevision));
        Assert.That(Find(_cargo, "mixed_gases"), Is.SameAs(item));
        Assert.That(_store.GetLocation(item.Id).ContainerId, Is.EqualTo(_cargo.Id));
        Assert.That(_state.TotalExecutions, Is.Zero);
        Assert.That(_state.Revision, Is.Zero);
        Assert.That(Count(_state.Reserved, "mixed_gases"), Is.Zero);
    }

    [TestCase(1)]
    [TestCase(2)]
    public void FailedCancellationInstallationKeepsReservationsAndPayment(int stage)
    {
        Seed("mixed_gases", 3);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 3, 0), Is.EqualTo(CraftingResult.Success));
        var balance = _account.Balance;
        var revision = _state.Revision;
        _service.InstallationStage = step => { if (step == stage) throw new InvalidOperationException("Injected failure"); };
        Assert.That(_service.CancelPending(_state, _cargo), Is.EqualTo(CraftingResult.InstallationFailed));
        Assert.That(_account.Balance, Is.EqualTo(balance));
        Assert.That(_state.Revision, Is.EqualTo(revision));
        Assert.That(_state.TotalExecutions, Is.EqualTo(3));
        Assert.That(Count(_cargo, "mixed_gases"), Is.Zero);
        Assert.That(Count(_state.Reserved, "mixed_gases"), Is.EqualTo(3));
    }

    [Test]
    public void PickupPreservesWeaponStateAndRollsBackOnFailure()
    {
        Seed("vulcan_mk1", 1, _state.Collection.ItemContainer);
        var weapon = Find(_state.Collection.ItemContainer, "vulcan_mk1");
        Assert.That(weapon.WeaponRuntimeState!.TryAccept(1, 1, true), Is.True);
        _service.InstallationStage = _ => throw new InvalidOperationException("Injected failure");
        Assert.That(_service.Pickup(_state, _cargo, weapon.Id, 1), Is.EqualTo(CraftingResult.InstallationFailed));
        Assert.That(_store.GetLocation(weapon.Id).ContainerId, Is.EqualTo(_state.Collection.ItemContainer.Id));
        Assert.That(Count(_cargo, "vulcan_mk1"), Is.Zero);
        _service.InstallationStage = null;
        Assert.That(_service.Pickup(_state, _cargo, weapon.Id, 1), Is.EqualTo(CraftingResult.Success));
        Assert.That(Find(_cargo, "vulcan_mk1"), Is.SameAs(weapon));
        Assert.That(_store.GetLocation(weapon.Id).ContainerId, Is.EqualTo(_cargo.Id));
        Assert.That(_service.Pickup(_state, _cargo, weapon.Id, 1), Is.EqualTo(CraftingResult.UnknownItem));
    }

    [Test]
    public void FullCargoLeavesCompletedItemsAtStation()
    {
        _cargo = _store.CreateContainer(1);
        Seed("mixed_gases", 1);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 1, 0), Is.EqualTo(CraftingResult.Success));
        Seed("vulcan_mk1", 1);
        _service.Advance(Duration);
        var output = Find(_state.Collection.ItemContainer, "hydrogen");
        Assert.That(_service.Pickup(_state, _cargo, output.Id, 1), Is.EqualTo(CraftingResult.CapacityExceeded));
        Assert.That(Find(_state.Collection.ItemContainer, "hydrogen"), Is.SameAs(output));
    }

    [Test]
    public void AccountsAndStationsHaveIndependentQueuesAndCannotCollectEachOthersItems()
    {
        var other = _service.GetOrCreate(10, new CurrencyAccount(2, 1000));
        var elsewhere = _service.GetOrCreate(11, _account);
        Seed("mixed_gases", 3);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 1, 0), Is.EqualTo(CraftingResult.Success));
        Assert.That(_service.Enqueue(other, _cargo, _recipe, 1, 0), Is.EqualTo(CraftingResult.Success));
        Assert.That(_service.Enqueue(elsewhere, _cargo, _recipe, 1, 0), Is.EqualTo(CraftingResult.Success));
        _service.Advance(Duration);
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(1));
        Assert.That(Count(other.Collection.ItemContainer, "hydrogen"), Is.EqualTo(1));
        Assert.That(Count(elsewhere.Collection.ItemContainer, "hydrogen"), Is.EqualTo(1));
        var output = Find(other.Collection.ItemContainer, "hydrogen");
        Assert.That(_service.Pickup(_state, _cargo, output.Id, 1), Is.EqualTo(CraftingResult.UnknownItem));
    }

    [Test]
    public void StationDestructionDestroysAllPlayersReservationsAndCompletedItems()
    {
        var other = _service.GetOrCreate(10, new CurrencyAccount(2, 1000));
        var elsewhere = _service.GetOrCreate(11, _account);
        Seed("mixed_gases", 6);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 3, 0), Is.EqualTo(CraftingResult.Success));
        Assert.That(_service.Enqueue(other, _cargo, _recipe, 3, 0), Is.EqualTo(CraftingResult.Success));
        _service.Advance(Duration);
        var output = Find(_state.Collection.ItemContainer, "hydrogen");
        var balance = _account.Balance;
        _service.DestroyStation(10);
        Assert.That(_state.Destroyed, Is.True);
        Assert.That(other.Destroyed, Is.True);
        Assert.That(elsewhere.Destroyed, Is.False);
        Assert.That(_service.TryGet(10, 1, out _), Is.False);
        Assert.That(_service.TryGet(10, 2, out _), Is.False);
        Assert.That(_account.Balance, Is.EqualTo(balance));
        Assert.Throws<KeyNotFoundException>(() => _store.GetItem(output.Id));
        _service.Advance(Duration * 10);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 1, 0), Is.EqualTo(CraftingResult.InvalidState));
    }

    [Test]
    public void CapacityIsReservedBeforeAcceptingWork()
    {
        Seed("vulcan_mk1", ItemContainer.MaxCapacity - 1, _state.Collection.ItemContainer);
        Seed("mixed_gases", 1);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 1, 0), Is.EqualTo(CraftingResult.CapacityExceeded));
        Assert.That(_account.Balance, Is.EqualTo(1000));
        Assert.That(Count(_cargo, "mixed_gases"), Is.EqualTo(1));
        Assert.That(_state.TotalExecutions, Is.Zero);
    }

    [Test]
    public void InsufficientFundsAndComponentsNeverPartiallyReserve()
    {
        Seed("mixed_gases", 1);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 2, 0), Is.EqualTo(CraftingResult.InsufficientComponents));
        var expensive = new CraftingRecipeDefinition("expensive", "Expensive", "Expensive", "material",
            _recipe.Output, [new CraftingComponentDefinition("mixed_gases", 1)], 1, 1001);
        Assert.That(_service.Enqueue(_state, _cargo, expensive, 1, 0), Is.EqualTo(CraftingResult.InsufficientFunds));
        Assert.That(Count(_cargo, "mixed_gases"), Is.EqualTo(1));
        Assert.That(_account.Balance, Is.EqualTo(1000));
        Assert.That(_state.TotalExecutions, Is.Zero);
    }

    [Test]
    public void CommitCallbackRunsBeforeObserversAndObserverFailuresCannotUndoCommit()
    {
        Seed("mixed_gases", 3);
        var committed = false;
        var walletObserved = false;
        _cargo.Changed += () =>
        {
            Assert.That(committed, Is.True);
            Assert.That(_service.CancelPending(_state, _cargo), Is.EqualTo(CraftingResult.Busy));
            throw new InvalidOperationException("Observer failure");
        };
        _account.Changed += () => walletObserved = true;
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 3, 0, () => committed = true), Is.EqualTo(CraftingResult.Success));
        Assert.That(committed, Is.True);
        Assert.That(walletObserved, Is.True);
        Assert.That(_service.LastPublicationError, Is.TypeOf<InvalidOperationException>());
        Assert.That(_state.TotalExecutions, Is.EqualTo(3));
        Assert.That(Count(_cargo, "mixed_gases"), Is.Zero);
    }

    [Test]
    public void HugeRecipeQuantitiesFailWithoutOverflowingOrMutatingState()
    {
        Seed("mixed_gases", 1);
        var recipe = new CraftingRecipeDefinition("huge", "Huge", "Huge", "material", _recipe.Output,
            [new CraftingComponentDefinition("mixed_gases", long.MaxValue)], 1, 0);
        Assert.That(_service.Enqueue(_state, _cargo, recipe, 2, 0), Is.EqualTo(CraftingResult.Overflow));
        Assert.That(Count(_cargo, "mixed_gases"), Is.EqualTo(1));
        Assert.That(_account.Balance, Is.EqualTo(1000));
        Assert.That(_state.TotalExecutions, Is.Zero);
    }
}
