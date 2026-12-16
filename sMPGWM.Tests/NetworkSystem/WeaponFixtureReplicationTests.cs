using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Tests.Support;
using Array = Godot.Collections.Array;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class WeaponFixtureReplicationTests
{
    [Test]
    public void MixedWeaponsReplicateAndFixtureRemovalClearsHotbarWithoutSubscribers()
    {
        using var host = new ShipItemTestContext();
        using var client = new ShipItemTestContext();
        var fixtureSlot = host.EquipmentController.FindSlot("weapon_fixture");
        var mediumSlot = host.EquipmentController.FindSlot("weapon_2");
        var fixture = ItemFixture.Place(host.ItemStore, host.EquipmentController.ItemContainer, fixtureSlot, "advanced_weapon_fixture");
        ItemFixture.Place(host.ItemStore, host.EquipmentController.ItemContainer, host.EquipmentController.FindSlot("weapon_1"), "vulcan_mk1");
        var medium = ItemFixture.Place(host.ItemStore, host.EquipmentController.ItemContainer, mediumSlot, "plasma_mk1");
        ItemFixture.Place(host.ItemStore, host.EquipmentController.ItemContainer, host.EquipmentController.FindSlot("weapon_3"), "hercules_mk1");
        using var initial = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(initial, client.PlayerSession), Is.True);
        Assert.That(client.EquipmentController.EquipmentSnapshot.MaxWeaponSlots, Is.EqualTo(9));
        Assert.That(client.EquipmentController.EquipmentSnapshot.UsedWeaponSlots, Is.EqualTo(6));
        Assert.That(client.EquipmentController.EquipmentSnapshot.FreeWeaponSlots, Is.EqualTo(3));
        Assert.That(client.EquipmentController.EquipmentSnapshot.Slots[mediumSlot]!.Id, Is.EqualTo(medium.Id));
        Assert.That(client.EquipmentController.EquipmentSnapshot.Slots[mediumSlot]!.DefinitionId, Is.EqualTo("plasma_mk1"));
        using var transfers = new InventoryEquipmentTransferService(client.InventoryController, client.EquipmentController);
        using var hotbar = new ItemHotbarController(client.InventoryController, client.EquipmentController, transfers);
        var token = transfers.OpenEditSession();
        hotbar.SetEditSession(token);
        Assert.That(hotbar.Assign(new(token, hotbar.Revision, 0, ItemCellAddress.Equipment("weapon_2"), medium.Id,
            client.InventoryController.Revision, client.EquipmentController.Revision)), Is.EqualTo(HotbarResult.Success));
        Assert.That(hotbar.Resolve(0).Available, Is.True);
        var equipmentBefore = client.EquipmentController.EquipmentSnapshot;
        var inventoryBefore = client.InventoryController.InventorySnapshot;
        using var malformed = initial.Duplicate(true);
        malformed[5] = host.InventoryController.Revision + 1;
        malformed[6] = host.EquipmentController.Revision + 1;
        var badEquipment = malformed[8].AsGodotArray();
        malformed[7].AsGodotArray()[0] = badEquipment[fixtureSlot];
        badEquipment[fixtureSlot] = new Array();
        Assert.That(ItemSnapshotCodec.Apply(malformed, client.PlayerSession), Is.False);
        Assert.That(client.EquipmentController.EquipmentSnapshot, Is.SameAs(equipmentBefore));
        Assert.That(client.InventoryController.InventorySnapshot, Is.SameAs(inventoryBefore));
        Assert.That(hotbar.Entries[0], Is.TypeOf<WeaponHotbarBinding>());
        Assert.That(host.Transfer(new(0, ItemCellAddress.Equipment("weapon_fixture"), fixture.Id,
            ItemCellAddress.Inventory(0), null, host.InventoryController.Revision, host.EquipmentController.Revision)), Is.EqualTo(TransferResult.Success));
        using var removed = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(removed, client.PlayerSession), Is.True);
        Assert.That(client.EquipmentController.EquipmentSnapshot.MaxWeaponSlots, Is.Zero);
        Assert.That(client.EquipmentController.EquipmentSnapshot.UsedWeaponSlots, Is.Zero);
        Assert.That(hotbar.Entries[0], Is.Null);
        Assert.That(hotbar.Resolve(0).Available, Is.False);
        Assert.That(client.ItemStore.GetLocation(medium.Id).ContainerId, Is.EqualTo(client.InventoryController.ItemContainer.Id));
        Assert.That(client.ItemStore.GetLocation(fixture.Id).ContainerId, Is.EqualTo(client.InventoryController.ItemContainer.Id));
        Assert.That(ItemSnapshotCodec.Apply(removed, client.PlayerSession), Is.True);
        Assert.That(hotbar.Entries[0], Is.Null);
    }

    [Test]
    public void FixtureRemovalClearsWeaponBindingAndRetainsAbilitySelectionInOneHotbarChange()
    {
        using var host = new ShipItemTestContext();
        var fixture = ItemFixture.Place(host.ItemStore, host.EquipmentController.ItemContainer, host.EquipmentController.FindSlot("weapon_fixture"), "basic_weapon_fixture");
        ItemFixture.Place(host.ItemStore, host.EquipmentController.ItemContainer, host.EquipmentController.FindSlot("weapon_1"), "vulcan_mk1");
        using var transfers = new InventoryEquipmentTransferService(host.InventoryController, host.EquipmentController);
        using var state = new ItemHotbarState(new HotbarBinding[]
        {
            new WeaponHotbarBinding("weapon_1"),
            new EquipmentAbilityHotbarBinding("weapon_1", "shieldCapacityBoost"),
            new ActionHotbarBinding("retained")
        });
        using var hotbar = new ItemHotbarController(state, host.InventoryController, host.EquipmentController, transfers);
        var changes = 0;
        state.Changed += () => changes++;
        Assert.That(host.Transfer(new(0, ItemCellAddress.Equipment("weapon_fixture"), fixture.Id,
            ItemCellAddress.Inventory(0), null, host.InventoryController.Revision, host.EquipmentController.Revision)), Is.EqualTo(TransferResult.Success));
        Assert.That(hotbar.Entries[0], Is.Null);
        Assert.That(hotbar.Entries[1], Is.EqualTo(new EquipmentAbilityHotbarBinding("weapon_1", "shieldCapacityBoost")));
        Assert.That(hotbar.Resolve(1).Available, Is.False);
        Assert.That(hotbar.CaptureAbilitySelection(), Has.Length.EqualTo(1));
        Assert.That(hotbar.Entries[2], Is.EqualTo(new ActionHotbarBinding("retained")));
        Assert.That(changes, Is.EqualTo(1));
    }
}
