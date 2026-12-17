using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Tests.EquipmentSystem;

[Category("Godot")]
public sealed class ToolEquipmentTests
{
    [Test]
    public void DedicatedLaserCellsShareCapacityWithConsumableTypes()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var mining = Add(inventory, "mining_laser_mk1");
        Assert.That(Equip(inventory, equipment, mining, "tool_1"), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(Equip(inventory, equipment, mining, "weapon_1"), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(Equip(inventory, equipment, Add(inventory, "basic_tool_fixture"), "tool_fixture"), Is.EqualTo(TransferResult.Success));
        Assert.That(Equip(inventory, equipment, mining, "tool_1"), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.EquipmentSnapshot.FreeToolSlots, Is.EqualTo(4));
        Assert.That(equipment.EquipmentSnapshot.FreeWeaponSlots, Is.EqualTo(2));
        Assert.That(Equip(inventory, equipment, Add(inventory, "mining_laser_mk1"), "tool_2"), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(Equip(inventory, equipment, Add(inventory, "repairing_laser_mk1"), "tool_2"), Is.EqualTo(TransferResult.Success));
        var revision = equipment.Revision;
        var before = equipment.EquipmentSnapshot;
        var cargo = Add(inventory, "heal-mock-item");
        Assert.That(equipment.SetConsumable(cargo.DefinitionId, true, revision), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.SetConsumable(cargo.DefinitionId, true, revision), Is.EqualTo(TransferResult.StaleRevision));
        Assert.That(equipment.SetConsumable(cargo.DefinitionId, true, equipment.Revision), Is.EqualTo(TransferResult.NoChange));
        Assert.That(before.EquippedConsumables, Is.Empty);
        Assert.That(equipment.EquipmentSnapshot.EquippedConsumables, Is.EqualTo(new[] { cargo.DefinitionId }));
        Assert.That(inventory.ItemStore.GetItem(cargo.Id), Is.SameAs(cargo));
        Assert.That(equipment.SetConsumable("vulcan_mk1", true, equipment.Revision), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(equipment.SetConsumable("revive-mock-item", true, equipment.Revision), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.SetConsumable("disrupted-mock-item", true, equipment.Revision), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.EquipmentSnapshot.FreeToolSlots, Is.Zero);
        Assert.That(equipment.SetConsumable("mock_standard_consumable", true, equipment.Revision), Is.EqualTo(TransferResult.CapacityExceeded));
        Assert.That(inventory.ItemStore.UseOne(inventory.ItemContainer, cargo.Id, commit => { commit(); return true; }), Is.True);
        Assert.That(equipment.EquipmentSnapshot.FreeToolSlots, Is.Zero);
        Assert.That(equipment.SetConsumable(cargo.DefinitionId, false, equipment.Revision), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.EquipmentSnapshot.FreeToolSlots, Is.EqualTo(1));
        Assert.That(Equip(inventory, equipment, Add(inventory, "vulcan_mk1"), "tool_2"), Is.EqualTo(TransferResult.IncompatiblePlacement));
    }

    [Test]
    public void ShrinkingDropsExcessSelectionsBeforeLasersAndPreservesWeaponGroups()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var weapon = Add(inventory, "vulcan_mk1");
        Assert.That(Equip(inventory, equipment, weapon, "weapon_1"), Is.EqualTo(TransferResult.Success));
        var weaponSlot = equipment.FindSlot("weapon_1");
        Assert.That(equipment.SetWeaponGroups(weaponSlot, weapon.Id, equipment.Revision, false, true), Is.EqualTo(TransferResult.Success));
        Assert.That(Equip(inventory, equipment, Add(inventory, "advanced_tool_fixture"), "tool_fixture"), Is.EqualTo(TransferResult.Success));
        var mining = Add(inventory, "mining_laser_mk1");
        var repairing = Add(inventory, "repairing_laser_mk1");
        Assert.That(Equip(inventory, equipment, mining, "tool_1"), Is.EqualTo(TransferResult.Success));
        Assert.That(Equip(inventory, equipment, repairing, "tool_2"), Is.EqualTo(TransferResult.Success));
        var toolSlot = equipment.FindSlot("tool_1");
        Assert.That(equipment.SetWeaponGroups(toolSlot, mining.Id, equipment.Revision, true, true), Is.EqualTo(TransferResult.InvalidLocation));
        string[] types = ["heal-mock-item", "revive-mock-item", "disrupted-mock-item", "mock_standard_consumable"];
        foreach (var type in types)
            Assert.That(equipment.SetConsumable(type, true, equipment.Revision), Is.EqualTo(TransferResult.Success));
        mining.ToolRuntimeState!.TryPulse(10, 0.5);
        var replacement = Add(inventory, "basic_tool_fixture");
        var previous = equipment.EquipmentSnapshot;
        var location = inventory.ItemStore.GetLocation(replacement.Id);
        var fixtureSlot = equipment.FindSlot("tool_fixture");
        Assert.That(inventory.ItemStore.TransferItem(replacement.Id, location, new(equipment.ItemContainer.Id, fixtureSlot),
            inventory.Revision, equipment.Revision, equipment.ItemContainer.Entities[fixtureSlot]!.Id, commit: false), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.EquipmentSnapshot, Is.SameAs(previous));
        Assert.That(Equip(inventory, equipment, replacement, "tool_fixture"), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.EquipmentSnapshot.UsedToolSlots, Is.EqualTo(5));
        Assert.That(equipment.EquippedConsumables, Is.EqualTo(types[..3]));
        Assert.That(previous.EquippedConsumables, Is.EqualTo(types));
        Assert.That(inventory.ItemStore.GetLocation(repairing.Id).ContainerId, Is.EqualTo(equipment.ItemContainer.Id));
        Assert.That(equipment.EquipmentSnapshot.Slots[weaponSlot]!.Id, Is.EqualTo(weapon.Id));
        Assert.That(equipment.EquipmentSnapshot.WeaponGroupConfiguration.TryGetBinding(weaponSlot, weapon.Id, out var weaponGroup), Is.True);
        Assert.That(weaponGroup.Secondary && !weaponGroup.Primary, Is.True);
        Assert.That(equipment.EquipmentSnapshot.WeaponGroupConfiguration.Bindings, Has.Count.EqualTo(1));
        var spare = inventory.ItemContainer.Entities.Length - 1;
        Assert.That(inventory.ItemStore.TransferItem(replacement.Id, new(equipment.ItemContainer.Id, fixtureSlot),
            new(inventory.ItemContainer.Id, spare), equipment.Revision, inventory.Revision), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.EquippedConsumables, Is.Empty);
        Assert.That(equipment.EquipmentSnapshot.MaxToolSlots, Is.Zero);
        Assert.That(inventory.ItemStore.GetLocation(repairing.Id).ContainerId, Is.EqualTo(inventory.ItemContainer.Id));
        Assert.That(inventory.ItemStore.GetLocation(mining.Id).ContainerId, Is.EqualTo(inventory.ItemContainer.Id));
        Assert.That(mining.ToolRuntimeState.NextPulseTick, Is.EqualTo(40));
    }

    [Test]
    public void SnapshotPreservesConsumablesAndCadenceWithoutRewindingOnDelayedBaseline()
    {
        using var host = new ShipItemTestContext();
        using var client = new ShipItemTestContext();
        Assert.That(Equip(host.InventoryController, host.EquipmentController, Add(host.InventoryController, "advanced_tool_fixture"), "tool_fixture"), Is.EqualTo(TransferResult.Success));
        var mining = Add(host.InventoryController, "mining_laser_mk1");
        Assert.That(Equip(host.InventoryController, host.EquipmentController, mining, "tool_1"), Is.EqualTo(TransferResult.Success));
        var slot = host.EquipmentController.FindSlot("tool_1");
        Assert.That(host.EquipmentController.SetConsumable("heal-mock-item", true, host.EquipmentController.Revision), Is.EqualTo(TransferResult.Success));
        using var initial = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(initial, client.PlayerSession), Is.True);
        mining.ToolRuntimeState!.TryPulse(10, 0.5);
        using var advanced = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(advanced, client.PlayerSession), Is.True);
        Assert.That(ItemSnapshotCodec.Apply(initial, client.PlayerSession), Is.True);
        var replica = client.EquipmentController.EquipmentSnapshot.Slots[slot]!;
        Assert.That(replica.ToolRuntimeState!.Sequence, Is.EqualTo(1));
        Assert.That(replica.ToolRuntimeState.NextPulseTick, Is.EqualTo(40));
        Assert.That(client.EquipmentController.EquippedConsumables, Is.EqualTo(new[] { "heal-mock-item" }));
        using var malformed = ItemSnapshotCodec.Encode(host.PlayerSession);
        using var equipmentRows = malformed[8].AsGodotArray();
        using var row = equipmentRows[slot].AsGodotArray();
        row[3] = 40.5;
        Assert.That(ItemSnapshotCodec.Apply(malformed, client.PlayerSession), Is.False);
        Assert.That(client.EquipmentController.EquipmentSnapshot.Slots[slot]!.ToolRuntimeState, Is.SameAs(replica.ToolRuntimeState));
    }

    private static ItemEntity Add(InventoryController inventory, string definition)
    {
        Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, definition, 1), Is.EqualTo(InventoryResult.Success));
        for (var i = inventory.ItemContainer.Entities.Length - 1; i >= 0; i--)
            if (inventory.ItemContainer.Entities[i] is { } item && item.DefinitionId == definition) return item;
        throw new InvalidOperationException("Missing seeded item.");
    }

    private static TransferResult Equip(InventoryController inventory, EquipmentController equipment, ItemEntity item, string key)
    {
        var slot = equipment.FindSlot(key);
        return inventory.ItemStore.TransferItem(item.Id, inventory.ItemStore.GetLocation(item.Id), new(equipment.ItemContainer.Id, slot),
            inventory.Revision, equipment.Revision, equipment.ItemContainer.Entities[slot]?.Id);
    }
}
