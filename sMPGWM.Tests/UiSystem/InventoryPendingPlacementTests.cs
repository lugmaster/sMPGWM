using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class InventoryPendingPlacementTests
{
    [TestCase("cancel")]
    [TestCase("sort")]
    [TestCase("wrong-count")]
    [TestCase("wrong-id")]
    [TestCase("old-id")]
    [TestCase("skipped-revision")]
    public void UnmatchedOrCanceledConfirmationDoesNotMoveAnUnrelatedStack(string reason)
    {
        using var inventory = new InventoryController();
        var store = inventory.ItemStore;
        Assert.That(store.CreateItems(inventory.ItemContainer, "iron_ore", 7), Is.EqualTo(InventoryResult.Success));
        var state = new InventoryViewState();
        state.Reconcile(inventory.InventorySnapshot);
        var source = inventory.InventorySnapshot.Slots[0]!;
        var target = reason == "old-id" ? 0 : 1;
        state.ExpectPlacement(inventory.Revision, target, 10, source.DefinitionId,
            reason is "wrong-count" or "old-id" ? 4 : 3,
            reason == "wrong-id" ? ItemEntityId.Create() : null);
        if (reason == "cancel") state.ClearPendingPlacement();
        if (reason == "sort") state.SortRequested = true;
        Assert.That(store.TransferItem(source.Id, store.GetLocation(source.Id), new ItemLocation(inventory.ItemContainer.Id, 1),
            inventory.Revision, inventory.Revision, quantity: 3), Is.EqualTo(TransferResult.Success));
        if (reason == "skipped-revision")
            Assert.That(store.CreateItems(inventory.ItemContainer, "ion_thruster", 1), Is.EqualTo(InventoryResult.Success));
        state.Reconcile(inventory.InventorySnapshot);
        Assert.That(state.Layout[10], Is.Null);
        var firstOre = reason == "skipped-revision" ? 1 : 0;
        Assert.That(state.Layout[firstOre], Is.EqualTo(source.Id));
        Assert.That(state.Layout[firstOre + 1], Is.EqualTo(inventory.InventorySnapshot.Slots[1]!.Id));
        Assert.That(state.AllSort, Is.EqualTo(InventorySort.TypeAndTier));
    }

    [Test]
    public void EquivalentBaselineKeepsExpectationUntilMatchingNextRevisionArrives()
    {
        using var inventory = new InventoryController();
        var store = inventory.ItemStore;
        Assert.That(store.CreateItems(inventory.ItemContainer, "iron_ore", 7), Is.EqualTo(InventoryResult.Success));
        Assert.That(store.CreateItems(inventory.ItemContainer, "water", 1), Is.EqualTo(InventoryResult.Success));
        var state = new InventoryViewState();
        state.Reconcile(inventory.InventorySnapshot);
        var source = inventory.InventorySnapshot.Slots[0]!;
        state.ExpectPlacement(inventory.Revision, 2, 10, source.DefinitionId, 3);
        state.Reconcile(new InventorySnapshot(inventory.Revision, inventory.ItemContainer.Entities));
        Assert.That(store.TransferItem(source.Id, store.GetLocation(source.Id), new ItemLocation(inventory.ItemContainer.Id, 2),
            inventory.Revision, inventory.Revision, quantity: 3), Is.EqualTo(TransferResult.Success));
        state.Reconcile(inventory.InventorySnapshot);
        Assert.That(state.Layout[10], Is.EqualTo(inventory.InventorySnapshot.Slots[2]!.Id));
        Assert.That(state.Layout[1], Is.EqualTo(inventory.InventorySnapshot.Slots[1]!.Id));
        Assert.That(state.Layout[2], Is.Null);
        Assert.That(state.AllSort, Is.EqualTo(InventorySort.Custom));
    }
}
