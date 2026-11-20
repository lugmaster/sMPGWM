using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests;
[Category("Godot")]
public sealed class LocalBindingTests
{
    [Test]
    public void EqualRevisionRebindPreservesAssignmentsAndRevokesOldEdits()
    {
        var store = new ItemStore();
        using var inventory = new InventoryController(store);
        using var first = new EquipmentController(store);
        ItemFixture.Place(store, first.ItemContainer, first.FindSlot("weapon_fixture"), "basic_weapon_fixture");
        store.CreateItems(inventory.ItemContainer, "vulcan_mk1", 1);
        var a = inventory.InventorySnapshot.Slots[0]!;
        var slot = first.FindSlot("weapon_1");
        Assert.That(store.TransferItem(a.Id, store.GetLocation(a.Id), new(first.ItemContainer.Id, slot), inventory.Revision, first.Revision), Is.EqualTo(TransferResult.Success));
        using var transfers = new InventoryEquipmentTransferService(inventory, first);
        using var hotbar = new ItemHotbarController(inventory, first, transfers);
        var token = transfers.OpenEditSession();
        hotbar.SetEditSession(token);
        Assert.That(hotbar.Assign(new(token, hotbar.Revision, 0, ItemCellAddress.Equipment("weapon_1"), a.Id, inventory.Revision, first.Revision)), Is.EqualTo(HotbarResult.Success));
        Assert.That(hotbar.Resolve(0).DefinitionId, Is.EqualTo(a.DefinitionId));
        var revision = first.Revision;
        transfers.Unbind();
        hotbar.Unbind();
        Assert.That(transfers.Ready, Is.False);
        Assert.That(hotbar.Resolve(0).Available, Is.False);
        transfers.Rebind(inventory, first);
        transfers.Ready = true;
        hotbar.Rebind(inventory, first);
        Assert.That(first.Revision, Is.EqualTo(revision));
        Assert.That(hotbar.Resolve(0).DefinitionId, Is.EqualTo(a.DefinitionId));
        Assert.That(hotbar.Resolve(0).Available, Is.True);
        Assert.That(hotbar.Entries[0], Is.EqualTo(new WeaponHotbarBinding("weapon_1")));
        Assert.That(transfers.Transfer(new(token, ItemCellAddress.Equipment("weapon_1"), a.Id, ItemCellAddress.Inventory(0), null, inventory.Revision, first.Revision)), Is.EqualTo(TransferResult.InvalidSession));
    }
}
