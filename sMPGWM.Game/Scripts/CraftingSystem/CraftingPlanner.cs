using System;
using System.Collections.Generic;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.CraftingSystem;

public sealed class CraftingPlanner
{
    private readonly Dictionary<string, long> _inventory = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _remaining = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _required = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _bill = new(StringComparer.Ordinal);
    private readonly List<CraftingPlan.Step> _steps = new();
    private CraftingDependencies? _dependencies;
    private bool _craftSubcomponents, _preview;
    private long _balance, _fee, _duration;
    private int _limit, _executions;

    public void SetInventory(IReadOnlyList<ItemEntity?> cargo, IReadOnlyList<ItemEntity?> collection)
    {
        _inventory.Clear();
        Add(cargo);
        Add(collection);
    }

    public long GetAvailable(string itemId) => _inventory.GetValueOrDefault(itemId);

    private void Add(IReadOnlyList<ItemEntity?> items)
    {
        foreach (var item in items)
            if (item != null) _inventory[item.DefinitionId] = checked(_inventory.GetValueOrDefault(item.DefinitionId) + item.Count);
    }

    public bool CanCraft(CraftingRecipeDefinition recipe, CraftingDependencies? dependencies, bool craftSubcomponents,
        long balance, int executionLimit = CraftingService.MaxQueuedExecutions) =>
        Build(recipe, dependencies, craftSubcomponents, 1, balance, executionLimit) == CraftingResult.Success;

    public int GetMaximum(CraftingRecipeDefinition recipe, CraftingDependencies? dependencies, bool craftSubcomponents,
        long balance, int executionLimit = CraftingService.MaxQueuedExecutions)
    {
        var minimum = 0;
        var maximum = Math.Clamp(executionLimit, 0, CraftingService.MaxQueuedExecutions);
        while (minimum < maximum)
        {
            var amount = minimum + (maximum - minimum + 1) / 2;
            if (Build(recipe, dependencies, craftSubcomponents, amount, balance, executionLimit) == CraftingResult.Success)
                minimum = amount;
            else maximum = amount - 1;
        }
        return minimum;
    }

    public CraftingResult TryPlan(CraftingRecipeDefinition recipe, CraftingDependencies? dependencies,
        bool craftSubcomponents, int amount, long balance, int executionLimit, out CraftingPlan? plan)
    {
        plan = null;
        var result = Build(recipe, dependencies, craftSubcomponents, amount, balance, executionLimit);
        if (result != CraftingResult.Success) return result;
        var components = new CraftingComponentDefinition[_required.Count];
        var index = 0;
        foreach (var (id, quantity) in _required) components[index++] = new CraftingComponentDefinition(id, quantity);
        plan = new CraftingPlan(_steps.ToArray(), components, _executions, _fee, _duration);
        return CraftingResult.Success;
    }

    public CraftingComponentDefinition[] GetBillOfMaterials(CraftingRecipeDefinition recipe,
        CraftingDependencies? dependencies, bool craftSubcomponents, int amount)
    {
        if (Build(recipe, dependencies, craftSubcomponents, amount, long.MaxValue,
                CraftingService.MaxQueuedExecutions, preview: true) != CraftingResult.Success)
            return Array.Empty<CraftingComponentDefinition>();
        var components = new CraftingComponentDefinition[_bill.Count];
        var index = 0;
        foreach (var (id, quantity) in _bill) components[index++] = new CraftingComponentDefinition(id, quantity);
        return components;
    }

    private CraftingResult Build(CraftingRecipeDefinition recipe, CraftingDependencies? dependencies,
        bool craftSubcomponents, int amount, long balance, int executionLimit, bool preview = false)
    {
        _preview = preview;
        _bill.Clear();
        _steps.Clear();
        _required.Clear();
        _remaining.Clear();
        foreach (var (id, count) in _inventory) _remaining.Add(id, count);
        _dependencies = dependencies;
        _craftSubcomponents = craftSubcomponents && !recipe.IsMultiOutput;
        _balance = balance;
        _limit = Math.Clamp(executionLimit, 0, CraftingService.MaxQueuedExecutions);
        _executions = 0;
        _fee = 0;
        _duration = 0;
        if (amount <= 0 || amount > _limit) return CraftingResult.InvalidQuantity;
        if (_craftSubcomponents && dependencies == null) return CraftingResult.InvalidState;
        try { return Produce(recipe, amount); }
        catch (OverflowException) { return CraftingResult.Overflow; }
    }

    private CraftingResult Produce(CraftingRecipeDefinition recipe, int amount)
    {
        if (amount > _limit - _executions) return CraftingResult.InvalidQuantity;
        _ = checked(recipe.Output.Quantity * amount);
        for (var i = 0; i < recipe.AdditionalOutputs.Count; i++)
            _ = checked(recipe.AdditionalOutputs[i].Quantity * amount);
        _executions += amount;
        if (!_preview)
        {
            _fee = checked(_fee + recipe.CraftingFee * amount);
            if (_fee > _balance) return CraftingResult.InsufficientFunds;
        }
        var duration = checked((long)Math.Ceiling(recipe.ProductionTime * CraftingService.TicksPerSecond));
        if (duration <= 0 || recipe.CraftingFee < 0) return CraftingResult.InvalidState;
        _duration = checked(_duration + duration * amount);
        foreach (var component in recipe.RequiredComponents)
        {
            var quantity = checked(component.Quantity * amount);
            if (_preview) _bill[component.ItemId] = checked(_bill.GetValueOrDefault(component.ItemId) + quantity);
            var result = Require(component.ItemId, quantity);
            if (result != CraftingResult.Success) return result;
        }
        _steps.Add(new CraftingPlan.Step(recipe, amount, 0));
        return CraftingResult.Success;
    }

    private CraftingResult Require(string itemId, long quantity)
    {
        var available = _remaining.GetValueOrDefault(itemId);
        var consumed = Math.Min(available, quantity);
        if (consumed > 0)
        {
            _remaining[itemId] = available - consumed;
            _required[itemId] = checked(_required.GetValueOrDefault(itemId) + consumed);
            quantity -= consumed;
        }
        quantity = ConsumeProduced(itemId, quantity);
        if (quantity == 0) return CraftingResult.Success;
        var producer = _craftSubcomponents ? _dependencies!.GetRecipeIndex(itemId) : -1;
        if (producer < 0) return _preview ? CraftingResult.Success : CraftingResult.InsufficientComponents;
        var recipe = _dependencies!.GetRecipe(producer);
        var amount = quantity / recipe.Output.Quantity + (quantity % recipe.Output.Quantity == 0 ? 0 : 1);
        if (amount > _limit - _executions) return CraftingResult.InvalidQuantity;
        var result = Produce(recipe, (int)amount);
        if (result != CraftingResult.Success) return result;
        return ConsumeProduced(itemId, quantity) == 0 ? CraftingResult.Success : CraftingResult.InvalidState;
    }

    private long ConsumeProduced(string itemId, long quantity)
    {
        for (var index = 0; index < _steps.Count && quantity > 0; index++)
        {
            var step = _steps[index];
            if (step.Recipe.Output.ItemId != itemId) continue;
            var produced = checked(step.Recipe.Output.Quantity * step.Amount);
            var consumed = Math.Min(quantity, produced - step.ReservedOutputQuantity);
            if (consumed == 0) continue;
            _steps[index] = step with { ReservedOutputQuantity = checked(step.ReservedOutputQuantity + consumed) };
            quantity -= consumed;
        }
        return quantity;
    }
}
