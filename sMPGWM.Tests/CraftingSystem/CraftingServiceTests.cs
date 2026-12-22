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

    private static long RecipeDuration(string id) => (long)Math.Ceiling(GameplayDefinitions.Current.CraftingRecipes.GetById(id).ProductionTime * CraftingService.TicksPerSecond);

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
    public void TakeAllPreservesBothInventoriesOnFailureAndTransfersOriginalItemsOnRetry()
    {
        Seed("hydrogen", 3, _state.Collection.ItemContainer);
        Seed("vulcan_mk1", 1, _state.Collection.ItemContainer);
        var weapon = Find(_state.Collection.ItemContainer, "vulcan_mk1");
        var smallCargo = _store.CreateContainer(1);
        Assert.That(_service.PickupAll(_state, smallCargo), Is.EqualTo(CraftingResult.CapacityExceeded));
        Assert.That(Count(smallCargo, "hydrogen"), Is.Zero);
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(3));
        Assert.That(_state.Revision, Is.Zero);

        _service.InstallationStage = _ => throw new InvalidOperationException("Injected failure");
        Assert.That(_service.PickupAll(_state, _cargo), Is.EqualTo(CraftingResult.InstallationFailed));
        Assert.That(Count(_cargo, "hydrogen"), Is.Zero);
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(3));
        Assert.That(Find(_state.Collection.ItemContainer, "vulcan_mk1"), Is.SameAs(weapon));
        Assert.That(_state.Revision, Is.Zero);

        _service.InstallationStage = null;
        Assert.That(_service.PickupAll(_state, _cargo), Is.EqualTo(CraftingResult.Success));
        Assert.That(Count(_cargo, "hydrogen"), Is.EqualTo(3));
        Assert.That(Find(_cargo, "vulcan_mk1"), Is.SameAs(weapon));
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.Zero);
        Assert.That(Count(_state.Collection.ItemContainer, "vulcan_mk1"), Is.Zero);
    }

    [Test]
    public void ReservationsCombineCollectionAndCargoAndConsumeCollectionFirst()
    {
        Seed("mixed_gases", 2, _state.Collection.ItemContainer);
        Seed("mixed_gases", 2);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 3, 0), Is.EqualTo(CraftingResult.Success));
        Assert.That(Count(_state.Collection.ItemContainer, "mixed_gases"), Is.Zero);
        Assert.That(Count(_cargo, "mixed_gases"), Is.EqualTo(1));
        Assert.That(Count(_state.Reserved, "mixed_gases"), Is.EqualTo(3));
        _service.Advance(Duration * 3);
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(3));
    }

    [TestCase(1)]
    [TestCase(2)]
    public void CollectionReservationRollsBackOnInstallationFailure(int stage)
    {
        Seed("mixed_gases", 1, _state.Collection.ItemContainer);
        Seed("mixed_gases", 1);
        var collection = Find(_state.Collection.ItemContainer, "mixed_gases");
        var revision = _state.Collection.ItemContainer.Revision;
        _service.InstallationStage = step => { if (step == stage) throw new InvalidOperationException("Injected failure"); };
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 2, 0), Is.EqualTo(CraftingResult.InstallationFailed));
        Assert.That(Find(_state.Collection.ItemContainer, "mixed_gases"), Is.SameAs(collection));
        Assert.That(_state.Collection.ItemContainer.Revision, Is.EqualTo(revision));
        Assert.That(Count(_cargo, "mixed_gases"), Is.EqualTo(1));
        Assert.That(_account.Balance, Is.EqualTo(1000));
        Assert.That(_state.TotalExecutions, Is.Zero);
    }

    [Test]
    public void ElectrolysisRequiresWaterEvenWithAutomaticCraftingAndReturnsBothGases()
    {
        var data = GameplayDefinitions.Current;
        var dependencies = data.SpaceStations.GetById("refinery_station").CraftingDependencies;
        var water = data.CraftingRecipes.GetById("water_recipe");
        var electrolysis = data.CraftingRecipes.GetById("water_electrolysis_recipe");
        Seed("hydrogen", 1);
        Seed("oxygen", 1);
        Assert.That(_service.Enqueue(_state, _cargo, electrolysis, 1, 0, dependencies: dependencies,
            craftSubcomponents: true), Is.EqualTo(CraftingResult.InsufficientComponents));
        Assert.That(_state.TotalExecutions, Is.Zero);
        Assert.That(_account.Balance, Is.EqualTo(1000));

        Assert.That(_service.Enqueue(_state, _cargo, water, 1, 0), Is.EqualTo(CraftingResult.Success));
        var tick = RecipeDuration(water.Id);
        _service.Advance(tick);
        var collection = _state.Collection.ItemContainer;
        Assert.That(Count(_cargo, "hydrogen") + Count(_cargo, "oxygen"), Is.Zero);
        Assert.That(Count(collection, "water"), Is.EqualTo(1));
        Assert.That(_service.Enqueue(_state, _cargo, electrolysis, 1, tick, dependencies: dependencies,
            craftSubcomponents: true), Is.EqualTo(CraftingResult.Success));
        _service.Advance(tick + RecipeDuration(electrolysis.Id));
        Assert.That(Count(collection, "water"), Is.Zero);
        Assert.That(Count(collection, "hydrogen"), Is.EqualTo(1));
        Assert.That(Count(collection, "oxygen"), Is.EqualTo(1));
        Assert.That(_account.Balance, Is.EqualTo(1000 - water.CraftingFee - electrolysis.CraftingFee));
    }

    [Test]
    public void ElectrolysisRollsBackBothOutputsAndRefundsOnlyUnfinishedExecutions()
    {
        var recipe = GameplayDefinitions.Current.CraftingRecipes.GetById("water_electrolysis_recipe");
        var collection = _state.Collection.ItemContainer;
        Seed("water", 2);
        Assert.That(_service.Enqueue(_state, _cargo, recipe, 2, 0), Is.EqualTo(CraftingResult.Success));
        Assert.That(_state.OutputSlotBudget, Is.EqualTo(4));
        var tick = RecipeDuration(recipe.Id);
        _service.InstallationStage = _ => throw new InvalidOperationException("Injected completion failure");
        _service.Advance(tick);
        Assert.That(Count(_state.Reserved, "water"), Is.EqualTo(2));
        Assert.That(Count(collection, "hydrogen") + Count(collection, "oxygen"), Is.Zero);
        Assert.That(_state.OutputSlotBudget, Is.EqualTo(4));
        _service.InstallationStage = null;
        _service.Advance(tick);
        Assert.That(_state.OutputSlotBudget, Is.EqualTo(2));
        Assert.That(_service.CancelAll(_state, _cargo, tick), Is.EqualTo(CraftingResult.Success));
        Assert.That(_state.OutputSlotBudget, Is.Zero);
        Assert.That(Count(_cargo, "water"), Is.EqualTo(1));
        Assert.That(Count(collection, "hydrogen"), Is.EqualTo(1));
        Assert.That(Count(collection, "oxygen"), Is.EqualTo(1));
        Assert.That(_account.Balance, Is.EqualTo(1000 - recipe.CraftingFee));
    }

    [TestCase(1, CraftingResult.CapacityExceeded)]
    [TestCase(2, CraftingResult.Overflow)]
    public void AdditionalOutputsMustFitBeforeInputsOrCreditsAreReserved(int amount, CraftingResult expected)
    {
        var recipe = new CraftingRecipeDefinition("split", "Split", "Split", "material",
            new("hydrogen", 1), [new("water", 1)], 1, 2, [new("oxygen", long.MaxValue)]);
        Seed("water", amount);
        Assert.That(_service.Enqueue(_state, _cargo, recipe, amount, 0), Is.EqualTo(expected));
        Assert.That(Count(_cargo, "water"), Is.EqualTo(amount));
        Assert.That(_account.Balance, Is.EqualTo(1000));
        Assert.That(_state.TotalExecutions, Is.Zero);
    }

    [Test]
    public void ManufacturingBuildsQuantumConductorFromRefinedMaterialsInThreeSteps()
    {
        var data = GameplayDefinitions.Current;
        var dependencies = data.SpaceStations.GetById("manufacturing_station").CraftingDependencies;
        var recipe = data.CraftingRecipes.GetById("quantum_nano_graphite_conductor_recipe");
        var collection = _state.Collection.ItemContainer;
        Seed("graphene", 1);
        Seed("prismalith", 1);
        Seed("rare_earth_elements", 1);
        Seed("nyxorite", 1);
        Seed("luxorite", 1, collection);
        Assert.That(_service.Enqueue(_state, _cargo, recipe, 1, 0, dependencies: dependencies,
            craftSubcomponents: true), Is.EqualTo(CraftingResult.Success));
        var tick = 0L;
        foreach (var id in new[] { "nano_graphite_conductor_recipe", "quantum_interference_field_generator_recipe", recipe.Id })
        {
            Assert.That(_state.ActiveRecipeId, Is.EqualTo(id));
            tick += RecipeDuration(id);
            _service.Advance(tick);
        }
        Assert.That(_state.TotalExecutions, Is.Zero);
        Assert.That(Count(collection, "quantum_nano_graphite_conductor"), Is.EqualTo(1));
        Assert.That(Count(collection, "nano_graphite_conductor"), Is.Zero);
        Assert.That(Count(collection, "quantum_interference_field_generator"), Is.Zero);
    }

    [Test]
    public void SubcomponentPlanReservesNothingUntilSuppliedThenCompletesInDependencyOrder()
    {
        var recipe = GameplayDefinitions.Current.CraftingRecipes.GetById("replicator_engine_recipe");
        var dependencies = GameplayDefinitions.Current.SpaceStations.GetById("manufacturing_station").CraftingDependencies;
        Seed("copper", 1);
        Seed("silicon", 1, _state.Collection.ItemContainer);
        Assert.That(_service.Enqueue(_state, _cargo, recipe, 1, 0, dependencies: dependencies,
            craftSubcomponents: true), Is.EqualTo(CraftingResult.InsufficientComponents));
        Assert.That(Count(_cargo, "copper"), Is.EqualTo(1));
        Assert.That(Count(_state.Collection.ItemContainer, "silicon"), Is.EqualTo(1));
        Assert.That(_account.Balance, Is.EqualTo(1000));
        Assert.That(_state.TotalExecutions, Is.Zero);

        Seed("copper", 1);
        Assert.That(_service.Enqueue(_state, _cargo, recipe, 1, 0, dependencies: dependencies,
            craftSubcomponents: true), Is.EqualTo(CraftingResult.Success));
        Assert.That(_state.TotalExecutions, Is.EqualTo(2));
        Assert.That(_state.ActiveRecipeId, Is.EqualTo("silicon_conductor_recipe"));
        Assert.That(_account.Balance, Is.EqualTo(952));
        _service.Advance(RecipeDuration("silicon_conductor_recipe"));
        Assert.That(_state.ActiveRecipeId, Is.EqualTo("replicator_engine_recipe"));
        Assert.That(Count(_state.Reserved, "silicon_conductor"), Is.EqualTo(1));
        Assert.That(Count(_state.Collection.ItemContainer, "silicon_conductor"), Is.Zero);
        _service.Advance(RecipeDuration("silicon_conductor_recipe") + RecipeDuration("replicator_engine_recipe"));
        Assert.That(_state.TotalExecutions, Is.Zero);
        Assert.That(Count(_state.Collection.ItemContainer, "replicator_engine"), Is.EqualTo(1));
        Assert.That(Count(_state.Reserved, "copper"), Is.Zero);
        Assert.That(Count(_state.Reserved, "silicon_conductor"), Is.Zero);
    }

    [Test]
    public void CancelSubcomponentPlanRefundsAllUnfinishedInputsAndFees()
    {
        var recipe = GameplayDefinitions.Current.CraftingRecipes.GetById("replicator_engine_recipe");
        var dependencies = GameplayDefinitions.Current.SpaceStations.GetById("manufacturing_station").CraftingDependencies;
        Seed("copper", 2);
        Seed("silicon", 1);
        Assert.That(_service.Enqueue(_state, _cargo, recipe, 1, 0, dependencies: dependencies,
            craftSubcomponents: true), Is.EqualTo(CraftingResult.Success));
        Assert.That(_service.CancelAll(_state, _cargo, 0), Is.EqualTo(CraftingResult.Success));
        Assert.That(_account.Balance, Is.EqualTo(1000));
        Assert.That(Count(_cargo, "copper"), Is.EqualTo(2));
        Assert.That(Count(_cargo, "silicon"), Is.EqualTo(1));
        Assert.That(_state.TotalExecutions, Is.Zero);
        _service.Advance(RecipeDuration("silicon_conductor_recipe"));
        Assert.That(Count(_state.Collection.ItemContainer, "silicon_conductor"), Is.Zero);
        Assert.That(Count(_state.Collection.ItemContainer, "replicator_engine"), Is.Zero);
        Assert.That(Count(_state.Reserved, "silicon_conductor"), Is.Zero);
    }

    [Test]
    public void CancelAfterSubcomponentsCompleteRefundsProducedInputsForUnstartedParents()
    {
        var recipe = GameplayDefinitions.Current.CraftingRecipes.GetById("replicator_engine_recipe");
        var dependencies = GameplayDefinitions.Current.SpaceStations.GetById("manufacturing_station").CraftingDependencies;
        Seed("copper", 4);
        Seed("silicon", 2);
        Assert.That(_service.Enqueue(_state, _cargo, recipe, 2, 0, dependencies: dependencies,
            craftSubcomponents: true), Is.EqualTo(CraftingResult.Success));
        _service.Advance(2 * RecipeDuration("silicon_conductor_recipe"));
        Assert.That(_state.ActiveRecipeId, Is.EqualTo("replicator_engine_recipe"));
        Assert.That(_service.CancelAll(_state, _cargo, 0), Is.EqualTo(CraftingResult.Success));
        Assert.That(Count(_cargo, "silicon_conductor"), Is.EqualTo(2));
        Assert.That(Count(_cargo, "copper"), Is.EqualTo(2));
        Assert.That(_account.Balance, Is.EqualTo(964));
        _service.Advance(2 * RecipeDuration("silicon_conductor_recipe") + RecipeDuration("replicator_engine_recipe"));
        Assert.That(Count(_state.Collection.ItemContainer, "replicator_engine"), Is.Zero);
        Assert.That(Count(_state.Reserved, "silicon_conductor"), Is.Zero);
    }

    [Test]
    public void IntermediateBatchSurplusGoesToCollectionAndCompletionRollbackPreservesReservation()
    {
        var producer = new CraftingRecipeDefinition("producer", "Producer", "Producer", "material",
            new CraftingComponentDefinition("hydrogen", 3), [new CraftingComponentDefinition("mixed_gases", 1)], 1, 2);
        var parent = new CraftingRecipeDefinition("parent", "Parent", "Parent", "product",
            new CraftingComponentDefinition("replicator_engine", 1), [new CraftingComponentDefinition("hydrogen", 1)], 1, 3);
        var dependencies = new CraftingDependencies([producer, parent], [0, 1]);
        Seed("mixed_gases", 1);
        Assert.That(_service.Enqueue(_state, _cargo, parent, 1, 0, dependencies: dependencies,
            craftSubcomponents: true), Is.EqualTo(CraftingResult.Success));
        _service.InstallationStage = _ => throw new InvalidOperationException("Injected completion failure");
        _service.Advance(CraftingService.TicksPerSecond);
        Assert.That(Count(_state.Reserved, "mixed_gases"), Is.EqualTo(1));
        Assert.That(Count(_state.Reserved, "hydrogen"), Is.Zero);
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.Zero);
        Assert.That(_state.TotalExecutions, Is.EqualTo(2));
        _service.InstallationStage = null;
        _service.Advance(CraftingService.TicksPerSecond + 1);
        Assert.That(Count(_state.Reserved, "hydrogen"), Is.EqualTo(1));
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(2));
        _service.Advance(2 * CraftingService.TicksPerSecond);
        Assert.That(Count(_state.Collection.ItemContainer, "replicator_engine"), Is.EqualTo(1));
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(2));
        Assert.That(Count(_state.Reserved, "hydrogen"), Is.Zero);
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
    public void CancelAllRefundsActiveAndPendingWorkAndKeepsCompletedOutput()
    {
        Seed("mixed_gases", 4);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 4, 0), Is.EqualTo(CraftingResult.Success));
        _service.Advance(Duration);
        var deadline = _state.ActiveDeadlineTick;
        Assert.That(_service.CancelAll(_state, _cargo, 0), Is.EqualTo(CraftingResult.Success));
        Assert.That(_state.ActiveDeadlineTick, Is.Zero);
        Assert.That(_state.TotalExecutions, Is.Zero);
        Assert.That(_account.Balance, Is.EqualTo(1000 - _recipe.CraftingFee));
        Assert.That(Count(_cargo, "mixed_gases"), Is.EqualTo(3));
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(1));
        Assert.That(_service.CancelAll(_state, _cargo, 0), Is.EqualTo(CraftingResult.NothingToCancel));
        _service.Advance(deadline);
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(1));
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
        Assert.That(_service.CancelAll(_state, _cargo, 0), Is.EqualTo(CraftingResult.Success));
        Assert.That(Count(_cargo, "mixed_gases"), Is.EqualTo(50));
        Assert.That(Count(_state.Collection.ItemContainer, "mixed_gases"), Is.EqualTo(2));
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(1));
        _service.Advance(Duration * 2);
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(1));
    }

    [Test]
    public void CancelRecipeRemovesMiddleQueueGroupsAndPreservesActiveTimerAndOrder()
    {
        var oxygen = GameplayDefinitions.Current.CraftingRecipes.GetById("oxygen_recipe");
        var nitrogen = GameplayDefinitions.Current.CraftingRecipes.GetById("nitrogen_recipe");
        Seed("mixed_gases", 4);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 1, 0), Is.EqualTo(CraftingResult.Success));
        Assert.That(_service.Enqueue(_state, _cargo, oxygen, 2, 0), Is.EqualTo(CraftingResult.Success));
        Assert.That(_service.Enqueue(_state, _cargo, nitrogen, 1, 0), Is.EqualTo(CraftingResult.Success));
        var deadline = _state.ActiveDeadlineTick;
        var balance = _account.Balance;
        Assert.That(_service.CancelRecipe(_state, _cargo, oxygen.Id, Duration / 2), Is.EqualTo(CraftingResult.Success));
        Assert.That(_state.TotalExecutions, Is.EqualTo(2));
        Assert.That(_state.ActiveDeadlineTick, Is.EqualTo(deadline));
        Assert.That(_state.Batches[0].Recipe, Is.SameAs(_recipe));
        Assert.That(_state.Batches[1].Recipe, Is.SameAs(nitrogen));
        Assert.That(_account.Balance, Is.EqualTo(balance + 2 * oxygen.CraftingFee));
        Assert.That(Count(_cargo, "mixed_gases"), Is.EqualTo(2));
        Assert.That(Count(_state.Reserved, "mixed_gases"), Is.EqualTo(2));
        _service.Advance(deadline + RecipeDuration(nitrogen.Id));
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(1));
        Assert.That(Count(_state.Collection.ItemContainer, "nitrogen"), Is.EqualTo(1));
        Assert.That(Count(_state.Collection.ItemContainer, "oxygen"), Is.Zero);
    }

    [Test]
    public void CancelActiveRecipeStartsNextUnrelatedRecipeFromCancellationTick()
    {
        var oxygen = GameplayDefinitions.Current.CraftingRecipes.GetById("oxygen_recipe");
        Seed("mixed_gases", 3);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 2, 0), Is.EqualTo(CraftingResult.Success));
        Assert.That(_service.Enqueue(_state, _cargo, oxygen, 1, 0), Is.EqualTo(CraftingResult.Success));
        var tick = Duration / 2;
        Assert.That(_service.CancelRecipe(_state, _cargo, _recipe.Id, tick), Is.EqualTo(CraftingResult.Success));
        Assert.That(_state.ActiveRecipeId, Is.EqualTo(oxygen.Id));
        Assert.That(_state.TotalExecutions, Is.EqualTo(1));
        Assert.That(_state.ActiveDeadlineTick, Is.EqualTo(tick + RecipeDuration(oxygen.Id)));
        Assert.That(_account.Balance, Is.EqualTo(1000 - oxygen.CraftingFee));
        Assert.That(Count(_cargo, "mixed_gases"), Is.EqualTo(2));
        _service.Advance(_state.ActiveDeadlineTick);
        Assert.That(Count(_state.Collection.ItemContainer, "oxygen"), Is.EqualTo(1));
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.Zero);
    }

    [Test]
    public void CancelRecipeRemovesAllMatchingEnqueueGroupsIncludingActiveOnlyWork()
    {
        Seed("mixed_gases", 3);
        for (var index = 0; index < 3; index++)
            Assert.That(_service.Enqueue(_state, _cargo, _recipe, 1, 0), Is.EqualTo(CraftingResult.Success));
        Assert.That(_state.Batches[0].GroupId, Is.Not.EqualTo(_state.Batches[1].GroupId));
        Assert.That(_service.CancelRecipe(_state, _cargo, _recipe.Id, 1), Is.EqualTo(CraftingResult.Success));
        Assert.That(_state.TotalExecutions, Is.Zero);
        Assert.That(_state.ActiveDeadlineTick, Is.Zero);
        Assert.That(_account.Balance, Is.EqualTo(1000));
        Assert.That(Count(_cargo, "mixed_gases"), Is.EqualTo(3));
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 1, 1), Is.EqualTo(CraftingResult.Success));
        Assert.That(_service.CancelAll(_state, _cargo, 2), Is.EqualTo(CraftingResult.Success));
        Assert.That(_state.TotalExecutions, Is.Zero);
        Assert.That(_account.Balance, Is.EqualTo(1000));
        _service.Advance(Duration * 4);
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.Zero);
    }

    [Test]
    public void CancellingAnIntermediateRecipeRemovesItsWholeDependencyGroup()
    {
        var recipe = GameplayDefinitions.Current.CraftingRecipes.GetById("replicator_engine_recipe");
        var dependencies = GameplayDefinitions.Current.SpaceStations.GetById("manufacturing_station").CraftingDependencies;
        Seed("copper", 2);
        Seed("silicon", 1);
        Seed("mixed_gases", 1);
        Assert.That(_service.Enqueue(_state, _cargo, recipe, 1, 0, dependencies: dependencies,
            craftSubcomponents: true), Is.EqualTo(CraftingResult.Success));
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 1, 0), Is.EqualTo(CraftingResult.Success));
        Assert.That(_service.CancelRecipe(_state, _cargo, "silicon_conductor_recipe", 1), Is.EqualTo(CraftingResult.Success));
        Assert.That(_state.TotalExecutions, Is.EqualTo(1));
        Assert.That(_state.ActiveRecipeId, Is.EqualTo(_recipe.Id));
        Assert.That(_account.Balance, Is.EqualTo(1000 - _recipe.CraftingFee));
        Assert.That(Count(_cargo, "copper"), Is.EqualTo(2));
        Assert.That(Count(_cargo, "silicon"), Is.EqualTo(1));
        Assert.That(Count(_state.Reserved, "mixed_gases"), Is.EqualTo(1));
    }

    [Test]
    public void CancellingOtherWorkRetainsCompletedAndFutureIntermediateInputs()
    {
        var recipe = GameplayDefinitions.Current.CraftingRecipes.GetById("replicator_engine_recipe");
        var dependencies = GameplayDefinitions.Current.SpaceStations.GetById("manufacturing_station").CraftingDependencies;
        Seed("copper", 4);
        Seed("silicon", 2);
        Seed("mixed_gases", 1);
        Assert.That(_service.Enqueue(_state, _cargo, recipe, 2, 0, dependencies: dependencies,
            craftSubcomponents: true), Is.EqualTo(CraftingResult.Success));
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 1, 0), Is.EqualTo(CraftingResult.Success));
        var conductorDuration = RecipeDuration("silicon_conductor_recipe");
        _service.Advance(conductorDuration);
        var deadline = _state.ActiveDeadlineTick;
        Assert.That(_service.CancelRecipe(_state, _cargo, _recipe.Id, conductorDuration + 1), Is.EqualTo(CraftingResult.Success));
        Assert.That(_state.ActiveDeadlineTick, Is.EqualTo(deadline));
        Assert.That(_state.TotalExecutions, Is.EqualTo(3));
        Assert.That(Count(_state.Reserved, "silicon_conductor"), Is.EqualTo(1));
        Assert.That(Count(_state.Reserved, "copper"), Is.EqualTo(3));
        Assert.That(Count(_state.Reserved, "silicon"), Is.EqualTo(1));
        Assert.That(Count(_cargo, "mixed_gases"), Is.EqualTo(1));
        _service.Advance(2 * conductorDuration + 2 * RecipeDuration(recipe.Id));
        Assert.That(Count(_state.Collection.ItemContainer, "replicator_engine"), Is.EqualTo(2));
        Assert.That(_state.TotalExecutions, Is.Zero);
    }

    [Test]
    public void UnknownRecipeCancellationLeavesQueueAndRevisionsUntouched()
    {
        Seed("mixed_gases", 1);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 1, 0), Is.EqualTo(CraftingResult.Success));
        var revision = _state.Revision;
        var balance = _account.Balance;
        Assert.That(_service.CancelRecipe(_state, _cargo, "oxygen_recipe", 0), Is.EqualTo(CraftingResult.NothingToCancel));
        Assert.That(_state.Revision, Is.EqualTo(revision));
        Assert.That(_account.Balance, Is.EqualTo(balance));
        Assert.That(_state.TotalExecutions, Is.EqualTo(1));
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
        Assert.That(_service.CancelAll(_state, _cargo, 0), Is.EqualTo(CraftingResult.Success));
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
    public void FailedEnqueueAndCancellationRollBackToTheLastCommittedQueue(int stage)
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

        _service.InstallationStage = null;
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 3, 0), Is.EqualTo(CraftingResult.Success));
        var balance = _account.Balance;
        var revision = _state.Revision;
        _service.InstallationStage = step => { if (step == stage) throw new InvalidOperationException("Injected failure"); };
        Assert.That(_service.CancelAll(_state, _cargo, 0), Is.EqualTo(CraftingResult.InstallationFailed));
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
            Assert.That(_service.CancelAll(_state, _cargo, 0), Is.EqualTo(CraftingResult.Busy));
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
    [Test]
    public void CatchupSharesItsBudgetAndPreservesDeadlinesUntilAllDueWorkCompletes()
    {
        var amount = CraftingService.MaxCompletionsPerAdvance + 2;
        var other = _service.GetOrCreate(11, new CurrencyAccount(2, 1000));
        Seed("mixed_gases", amount * 2);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, amount, 0), Is.EqualTo(CraftingResult.Success));
        Assert.That(_service.Enqueue(other, _cargo, _recipe, amount, 0), Is.EqualTo(CraftingResult.Success));
        var tick = Duration * amount;
        _service.Advance(tick);
        var firstCount = Count(_state.Collection.ItemContainer, "hydrogen");
        var otherCount = Count(other.Collection.ItemContainer, "hydrogen");
        Assert.That(firstCount + otherCount, Is.EqualTo(CraftingService.MaxCompletionsPerAdvance));
        Assert.That(Math.Abs(firstCount - otherCount), Is.LessThanOrEqualTo(1));
        Assert.That(_state.ActiveDeadlineTick, Is.EqualTo((firstCount + 1) * Duration));
        var balance = _account.Balance;
        Assert.That(_service.CancelAll(_state, _cargo, 0), Is.EqualTo(CraftingResult.Busy));
        Assert.That(_account.Balance, Is.EqualTo(balance));
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 1, tick), Is.EqualTo(CraftingResult.Busy));
        _service.Advance(tick + 1);
        _service.Advance(tick + 2);
        Assert.That(_state.TotalExecutions, Is.Zero);
        Assert.That(other.TotalExecutions, Is.Zero);
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(amount));
        Assert.That(Count(other.Collection.ItemContainer, "hydrogen"), Is.EqualTo(amount));
        Assert.That(_service.CancelAll(_state, _cargo, 0), Is.EqualTo(CraftingResult.NothingToCancel));
    }

    [Test]
    public void ExhaustedAndDestroyedQueuesLeaveTheSchedulerAndCanBeReactivated()
    {
        var other = _service.GetOrCreate(11, new CurrencyAccount(2, 1000));
        Seed("mixed_gases", 4);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 1, 0), Is.EqualTo(CraftingResult.Success));
        Assert.That(_service.Enqueue(other, _cargo, _recipe, 1, 0), Is.EqualTo(CraftingResult.Success));
        _service.DestroyStation(10);
        _service.Advance(Duration);
        Assert.That(other.TotalExecutions, Is.Zero);
        Assert.That(Count(other.Collection.ItemContainer, "hydrogen"), Is.EqualTo(1));
        Assert.That(_service.Enqueue(other, _cargo, _recipe, 1, Duration), Is.EqualTo(CraftingResult.Success));
        _service.Advance(Duration * 2);
        Assert.That(Count(other.Collection.ItemContainer, "hydrogen"), Is.EqualTo(2));
        _service.Clear();
        var replacement = _service.GetOrCreate(12, _account);
        Assert.That(_service.Enqueue(replacement, _cargo, _recipe, 1, 0), Is.EqualTo(CraftingResult.Success));
        _service.Advance(Duration);
        Assert.That(Count(replacement.Collection.ItemContainer, "hydrogen"), Is.EqualTo(1));
    }

    [Test]
    public void FailedCompletionRollsBackAndDoesNotStarveOtherQueues()
    {
        var other = _service.GetOrCreate(11, new CurrencyAccount(2, 1000));
        Seed("mixed_gases", 2);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 1, 0), Is.EqualTo(CraftingResult.Success));
        Assert.That(_service.Enqueue(other, _cargo, _recipe, 1, 0), Is.EqualTo(CraftingResult.Success));
        var revision = _state.Revision;
        _service.InstallationStage = _ =>
        {
            if (Count(_state.Collection.ItemContainer, "hydrogen") != 0)
                throw new InvalidOperationException("Injected completion failure");
        };
        _service.Advance(Duration);
        Assert.That(_state.Revision, Is.EqualTo(revision));
        Assert.That(_state.TotalExecutions, Is.EqualTo(1));
        Assert.That(Count(_state.Reserved, "mixed_gases"), Is.EqualTo(1));
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.Zero);
        Assert.That(other.TotalExecutions, Is.Zero);
        _service.InstallationStage = null;
        _service.Advance(Duration + 1);
        Assert.That(_state.TotalExecutions, Is.Zero);
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(1));
    }

    [Test]
    public void WaitingAndIdleQueuesDoNotAllocateDuringAdvance()
    {
        Seed("mixed_gases", 1);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 1, 0), Is.EqualTo(CraftingResult.Success));
        for (var index = 0; index < 100; index++) _service.GetOrCreate(100 + index, _account);
        for (var index = 0; index < 100; index++) _service.Advance(0);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < 1000; index++) _service.Advance(0);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(allocated, Is.Zero);
        Assert.That(_state.TotalExecutions, Is.EqualTo(1));
    }

    [Test]
    public void WarmedCompletionsAllocateOnlyChangedItems()
    {
        const int completions = 100;
        Seed("mixed_gases", completions + 20);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, completions + 20, 0), Is.EqualTo(CraftingResult.Success));
        for (var index = 1; index <= 20; index++) _service.Advance(Duration * index);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 21; index <= completions + 20; index++) _service.Advance(Duration * index);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(allocated, Is.LessThanOrEqualTo(completions * 160));
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(completions + 20));
        Assert.That(_state.TotalExecutions, Is.Zero);
    }

    [Test]
    public void ReusedCompletionJournalPreservesSnapshotsAndRollsBackCurrentExecution()
    {
        Seed("mixed_gases", 3);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 3, 0), Is.EqualTo(CraftingResult.Success));
        _service.Advance(Duration);
        var first = _state.Collection.InventorySnapshot;
        var originalIds = _state.Collection.ItemContainer.Slots;
        var item = Find(_state.Collection.ItemContainer, "hydrogen");
        _service.InstallationStage = _ => throw new InvalidOperationException("Injected completion failure");
        _service.Advance(Duration * 2);
        Assert.That(_state.TotalExecutions, Is.EqualTo(2));
        Assert.That(Find(_state.Collection.ItemContainer, "hydrogen"), Is.SameAs(item));
        Assert.That(_state.Collection.ItemContainer.Slots, Is.SameAs(originalIds));
        _service.InstallationStage = null;
        _service.Advance(Duration * 3);
        Assert.That(first.Slots[0]!.Count, Is.EqualTo(1));
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(3));
        Assert.That(_store.GetItem(item.Id).Count, Is.EqualTo(3));
        Assert.That(_state.TotalExecutions, Is.Zero);
    }

    [Test]
    public void CatchupRetainsFirstPublicationFailureAndContinuesCommitting()
    {
        Seed("mixed_gases", 2);
        Assert.That(_service.Enqueue(_state, _cargo, _recipe, 2, 0), Is.EqualTo(CraftingResult.Success));
        var failure = new InvalidOperationException("First completion observer failed");
        _state.Changed += () => { if (_state.TotalExecutions == 1) throw failure; };
        _service.Advance(Duration * 2);
        Assert.That(_state.TotalExecutions, Is.Zero);
        Assert.That(Count(_state.Collection.ItemContainer, "hydrogen"), Is.EqualTo(2));
        Assert.That(_service.LastPublicationError, Is.SameAs(failure));
    }

}
