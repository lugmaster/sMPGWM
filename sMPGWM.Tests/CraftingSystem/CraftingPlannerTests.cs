using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.CraftingSystem;

public sealed class CraftingPlannerTests
{
    private static CraftingRecipeDefinition Recipe(string output, long quantity, long fee,
        params CraftingComponentDefinition[] inputs) => new(output + "_recipe", output, output, "material",
        new CraftingComponentDefinition(output, quantity), inputs, 1, fee);

    private static ItemEntity Item(string id, int quantity) => new(ItemEntityId.Create(),
        new ResourceItemDefinition(id, id, "resource", id, true, 1000, null!) { BaseValue = 1, Mass = 1 }, quantity);

    [Test]
    public void BillOfMaterialsIncludesRecursiveInputsEvenWhenInventoryIsEmpty()
    {
        var conductor = Recipe("conductor", 2, 2, new CraftingComponentDefinition("raw", 3));
        var engine = Recipe("engine", 1, 3, new CraftingComponentDefinition("conductor", 1));
        var product = Recipe("product", 1, 5, new CraftingComponentDefinition("engine", 1), new CraftingComponentDefinition("conductor", 1));
        var dependencies = new CraftingDependencies([conductor, engine, product], [0, 1, 2]);
        var planner = new CraftingPlanner();
        planner.SetInventory([], []);
        var bill = planner.GetBillOfMaterials(product, dependencies, true, 2);
        Assert.That(bill, Is.EquivalentTo(new[]
        {
            new CraftingComponentDefinition("engine", 2), new CraftingComponentDefinition("conductor", 4),
            new CraftingComponentDefinition("raw", 6)
        }));
        Assert.That(planner.GetMaximum(product, dependencies, true, 100), Is.Zero);
        Assert.That(planner.TryPlan(product, dependencies, true, 2, 100, 4096, out var plan), Is.EqualTo(CraftingResult.InsufficientComponents));
        Assert.That(plan, Is.Null);
    }

    [Test]
    public void BillOfMaterialsOnlyExpandsMissingSubcomponentsWhenEnabled()
    {
        var conductor = Recipe("conductor", 1, 2, new CraftingComponentDefinition("raw", 3));
        var product = Recipe("product", 1, 5, new CraftingComponentDefinition("conductor", 2));
        var dependencies = new CraftingDependencies([conductor, product], [0, 1]);
        var planner = new CraftingPlanner();
        planner.SetInventory([], [Item("conductor", 1)]);
        Assert.That(planner.GetBillOfMaterials(product, dependencies, true, 1), Is.EquivalentTo(new[]
        {
            new CraftingComponentDefinition("conductor", 2), new CraftingComponentDefinition("raw", 3)
        }));
        Assert.That(planner.GetBillOfMaterials(product, dependencies, false, 1), Is.EqualTo(new[]
        {
            new CraftingComponentDefinition("conductor", 2)
        }));
        var elsewhere = new CraftingDependencies([conductor, product], [1]);
        Assert.That(planner.GetBillOfMaterials(product, elsewhere, true, 1), Is.EqualTo(new[]
        {
            new CraftingComponentDefinition("conductor", 2)
        }));
    }

    [Test]
    public void DirectCraftingCombinesCargoAndStationCollection()
    {
        var recipe = Recipe("product", 1, 3, new CraftingComponentDefinition("raw", 2));
        var planner = new CraftingPlanner();
        planner.SetInventory([Item("raw", 1)], [Item("raw", 3)]);
        Assert.That(planner.GetAvailable("raw"), Is.EqualTo(4));
        Assert.That(planner.GetMaximum(recipe, null, false, 100), Is.EqualTo(2));
        Assert.That(planner.TryPlan(recipe, null, false, 2, 100, 4096, out var plan), Is.EqualTo(CraftingResult.Success));
        Assert.That(plan!.RequiredComponents, Is.EqualTo(new[] { new CraftingComponentDefinition("raw", 4) }));
        Assert.That(plan.TotalFee, Is.EqualTo(6));
        Assert.That(plan.Steps, Has.Length.EqualTo(1));
        Assert.That(plan.Steps[0].ReservedOutputQuantity, Is.Zero);
    }

    [Test]
    public void SharedSubcomponentsReuseSurplusWithoutDoubleCountingResources()
    {
        var conductor = Recipe("conductor", 3, 2, new CraftingComponentDefinition("raw", 2));
        var engine = Recipe("engine", 1, 3, new CraftingComponentDefinition("conductor", 1));
        var product = Recipe("product", 1, 5, new CraftingComponentDefinition("engine", 1), new CraftingComponentDefinition("conductor", 1));
        var dependencies = new CraftingDependencies([conductor, engine, product], [0, 1, 2]);
        var planner = new CraftingPlanner();
        planner.SetInventory([Item("raw", 2)], []);
        Assert.That(planner.GetMaximum(product, dependencies, true, 100), Is.EqualTo(1));
        Assert.That(planner.GetMaximum(product, dependencies, false, 100), Is.Zero);
        Assert.That(planner.TryPlan(product, dependencies, true, 1, 100, 4096, out var plan), Is.EqualTo(CraftingResult.Success));
        Assert.That(plan!.TotalExecutions, Is.EqualTo(3));
        Assert.That(plan.TotalFee, Is.EqualTo(10));
        Assert.That(plan.TotalDurationTicks, Is.EqualTo(3 * CraftingService.TicksPerSecond));
        Assert.That(plan.RequiredComponents, Is.EqualTo(new[] { new CraftingComponentDefinition("raw", 2) }));
        Assert.That(plan.Steps[0], Is.EqualTo(new CraftingPlan.Step(conductor, 1, 2)));
        Assert.That(plan.Steps[1], Is.EqualTo(new CraftingPlan.Step(engine, 1, 1)));
        Assert.That(plan.Steps[2], Is.EqualTo(new CraftingPlan.Step(product, 1, 0)));
    }

    [Test]
    public void ExistingComponentsAreConsumedBeforeCraftingOnlyMissingQuantity()
    {
        var conductor = Recipe("conductor", 2, 2, new CraftingComponentDefinition("raw", 1));
        var product = Recipe("product", 1, 5, new CraftingComponentDefinition("conductor", 3));
        var dependencies = new CraftingDependencies([conductor, product], [0, 1]);
        var planner = new CraftingPlanner();
        planner.SetInventory([Item("raw", 1)], [Item("conductor", 2)]);
        Assert.That(planner.TryPlan(product, dependencies, true, 1, 100, 4096, out var plan), Is.EqualTo(CraftingResult.Success));
        Assert.That(plan!.Steps[0], Is.EqualTo(new CraftingPlan.Step(conductor, 1, 1)));
        Assert.That(plan.RequiredComponents, Is.EquivalentTo(new[]
        {
            new CraftingComponentDefinition("raw", 1), new CraftingComponentDefinition("conductor", 2)
        }));
    }

    [Test]
    public void StationScopeFeesAndExecutionLimitApplyToEntireDependencyChain()
    {
        var conductor = Recipe("conductor", 1, 3, new CraftingComponentDefinition("raw", 1));
        var product = Recipe("product", 1, 5, new CraftingComponentDefinition("conductor", 1));
        var planner = new CraftingPlanner();
        planner.SetInventory([Item("raw", 8)], []);
        var dependencies = new CraftingDependencies([conductor, product], [0, 1]);
        Assert.That(planner.GetMaximum(product, dependencies, true, 15), Is.EqualTo(1));
        Assert.That(planner.GetMaximum(product, dependencies, true, 100, 3), Is.EqualTo(1));
        Assert.That(planner.TryPlan(product, dependencies, true, 2, 15, 4096, out _), Is.EqualTo(CraftingResult.InsufficientFunds));
        var otherStation = new CraftingDependencies([conductor, product], [1]);
        Assert.That(planner.TryPlan(product, otherStation, true, 1, 100, 4096, out _), Is.EqualTo(CraftingResult.InsufficientComponents));
    }

    [Test]
    public void MaximumDoesNotCountTheSameRawMaterialForTwoBranches()
    {
        var left = Recipe("left", 1, 0, new CraftingComponentDefinition("raw", 2));
        var right = Recipe("right", 1, 0, new CraftingComponentDefinition("raw", 2));
        var product = Recipe("product", 1, 0, new CraftingComponentDefinition("left", 1), new CraftingComponentDefinition("right", 1));
        var dependencies = new CraftingDependencies([left, right, product], [0, 1, 2]);
        var planner = new CraftingPlanner();
        planner.SetInventory([Item("raw", 3)], []);
        Assert.That(planner.GetMaximum(product, dependencies, true, 100), Is.Zero);
        planner.SetInventory([Item("raw", 8)], []);
        Assert.That(planner.GetMaximum(product, dependencies, true, 100), Is.EqualTo(2));
    }

    [Test]
    public void DependenciesRejectAmbiguousProducersAndCycles()
    {
        var first = Recipe("component", 1, 0, new CraftingComponentDefinition("raw", 1));
        var alternate = Recipe("component", 2, 0, new CraftingComponentDefinition("raw", 1));
        Assert.That(() => new CraftingDependencies([first, alternate], [1, 0]),
            Throws.ArgumentException.With.Message.Contains("one producer"));
        var dependencies = new CraftingDependencies([first, alternate], [1]);
        Assert.That(dependencies.GetRecipeIndex("component"), Is.EqualTo(1));
        Assert.That(dependencies.GetRecipeIndex("raw"), Is.EqualTo(-1));
        var a = Recipe("a", 1, 0, new CraftingComponentDefinition("b", 1));
        var b = Recipe("b", 1, 0, new CraftingComponentDefinition("a", 1));
        Assert.That(() => new CraftingDependencies([a, b], [0, 1]), Throws.ArgumentException.With.Message.Contains("cycle"));
    }

    [Test]
    public void OverflowFailsWithoutPublishingAPartialPlan()
    {
        var recipe = Recipe("product", 1, long.MaxValue, new CraftingComponentDefinition("raw", 1));
        var planner = new CraftingPlanner();
        planner.SetInventory([Item("raw", 3)], []);
        Assert.That(planner.TryPlan(recipe, null, false, 2, long.MaxValue, 4096, out var plan), Is.EqualTo(CraftingResult.Overflow));
        Assert.That(plan, Is.Null);
    }

    [Test]
    public void MaximumAndPlanRejectFinalOutputOverflow()
    {
        var recipe = Recipe("product", long.MaxValue, 0, new CraftingComponentDefinition("raw", 1));
        var planner = new CraftingPlanner();
        planner.SetInventory([Item("raw", 3)], []);
        Assert.That(planner.GetMaximum(recipe, null, false, long.MaxValue), Is.EqualTo(1));
        Assert.That(planner.TryPlan(recipe, null, false, 2, long.MaxValue, 4096, out var plan), Is.EqualTo(CraftingResult.Overflow));
        Assert.That(plan, Is.Null);
    }
}

