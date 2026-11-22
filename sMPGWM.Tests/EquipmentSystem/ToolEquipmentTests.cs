using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Tests.EquipmentSystem;

[Category("Godot")]
public sealed class ToolEquipmentTests
{
    [Test]
    public void ToolsUseTheirOwnWeightedCapacityAndCannotUseWeaponSlots()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var mining = Add(inventory, "mining_laser_mk1");
        Assert.That(Equip(inventory, equipment, mining, "tool_1"), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(Equip(inventory, equipment, Add(inventory, "advanced_weapon_fixture"), "weapon_fixture"), Is.EqualTo(TransferResult.Success));
        Assert.That(Equip(inventory, equipment, mining, "tool_1"), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(Equip(inventory, equipment, mining, "weapon_1"), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(Equip(inventory, equipment, Add(inventory, "basic_tool_fixture"), "tool_fixture"), Is.EqualTo(TransferResult.Success));
        Assert.That(Equip(inventory, equipment, mining, "tool_1"), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.EquipmentSnapshot.FreeToolSlots, Is.EqualTo(1));
        Assert.That(equipment.EquipmentSnapshot.FreeWeaponSlots, Is.EqualTo(9));
        Assert.That(Equip(inventory, equipment, Add(inventory, "repairing_laser_mk1"), "tool_2"), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(Equip(inventory, equipment, Add(inventory, "vulcan_mk1"), "tool_2"), Is.EqualTo(TransferResult.IncompatiblePlacement));
    }

    [Test]
    public void FixtureDowngradeReturnsExcessToolsAndPreservesWeaponGroups()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        Assert.That(Equip(inventory, equipment, Add(inventory, "basic_weapon_fixture"), "weapon_fixture"), Is.EqualTo(TransferResult.Success));
        var weapon = Add(inventory, "vulcan_mk1");
        Assert.That(Equip(inventory, equipment, weapon, "weapon_1"), Is.EqualTo(TransferResult.Success));
        var weaponSlot = equipment.FindSlot("weapon_1");
        Assert.That(equipment.SetWeaponGroups(weaponSlot, weapon.Id, equipment.Revision, false, true), Is.EqualTo(TransferResult.Success));
        Assert.That(Equip(inventory, equipment, Add(inventory, "advanced_tool_fixture"), "tool_fixture"), Is.EqualTo(TransferResult.Success));
        var mining = Add(inventory, "mining_laser_mk1");
        var repairing = Add(inventory, "repairing_laser_mk1");
        Assert.That(Equip(inventory, equipment, mining, "tool_1"), Is.EqualTo(TransferResult.Success));
        Assert.That(Equip(inventory, equipment, repairing, "tool_9"), Is.EqualTo(TransferResult.Success));
        var toolSlot = equipment.FindSlot("tool_1");
        Assert.That(equipment.SetWeaponGroups(toolSlot, mining.Id, equipment.Revision, true, true), Is.EqualTo(TransferResult.Success));
        mining.ToolRuntimeState!.TryPulse(10, 0.5);
        var replacement = Add(inventory, "basic_tool_fixture");
        var previous = equipment.EquipmentSnapshot;
        var location = inventory.ItemStore.GetLocation(replacement.Id);
        var fixtureSlot = equipment.FindSlot("tool_fixture");
        Assert.That(inventory.ItemStore.TransferItem(replacement.Id, location, new(equipment.ItemContainer.Id, fixtureSlot),
            inventory.Revision, equipment.Revision, equipment.ItemContainer.Entities[fixtureSlot]!.Id, commit: false), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.EquipmentSnapshot, Is.SameAs(previous));
        Assert.That(Equip(inventory, equipment, replacement, "tool_fixture"), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.EquipmentSnapshot.UsedToolSlots, Is.EqualTo(2));
        Assert.That(inventory.ItemStore.GetLocation(repairing.Id).ContainerId, Is.EqualTo(inventory.ItemContainer.Id));
        Assert.That(equipment.EquipmentSnapshot.Slots[weaponSlot]!.Id, Is.EqualTo(weapon.Id));
        Assert.That(equipment.EquipmentSnapshot.WeaponGroupConfiguration.TryGetBinding(weaponSlot, weapon.Id, out var weaponGroup), Is.True);
        Assert.That(weaponGroup.Secondary && !weaponGroup.Primary, Is.True);
        Assert.That(equipment.EquipmentSnapshot.WeaponGroupConfiguration.TryGetBinding(toolSlot, mining.Id, out var toolGroup), Is.True);
        Assert.That(toolGroup.Primary && toolGroup.Secondary, Is.True);
        Assert.That(mining.ToolRuntimeState.NextPulseTick, Is.EqualTo(40));
    }

    [Test]
    public void SnapshotPreservesToolGroupsAndCadenceWithoutRewindingOnDelayedBaseline()
    {
        using var host = new ShipItemTestContext();
        using var client = new ShipItemTestContext();
        Assert.That(Equip(host.InventoryController, host.EquipmentController, Add(host.InventoryController, "advanced_tool_fixture"), "tool_fixture"), Is.EqualTo(TransferResult.Success));
        var mining = Add(host.InventoryController, "mining_laser_mk1");
        Assert.That(Equip(host.InventoryController, host.EquipmentController, mining, "tool_1"), Is.EqualTo(TransferResult.Success));
        var slot = host.EquipmentController.FindSlot("tool_1");
        Assert.That(host.EquipmentController.SetWeaponGroups(slot, mining.Id, host.EquipmentController.Revision, false, true), Is.EqualTo(TransferResult.Success));
        using var initial = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(initial, client.PlayerSession), Is.True);
        mining.ToolRuntimeState!.TryPulse(10, 0.5);
        using var advanced = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(advanced, client.PlayerSession), Is.True);
        Assert.That(ItemSnapshotCodec.Apply(initial, client.PlayerSession), Is.True);
        var replica = client.EquipmentController.EquipmentSnapshot.Slots[slot]!;
        Assert.That(replica.ToolRuntimeState!.Sequence, Is.EqualTo(1));
        Assert.That(replica.ToolRuntimeState.NextPulseTick, Is.EqualTo(40));
        Assert.That(client.EquipmentController.EquipmentSnapshot.WeaponGroupConfiguration.TryGetBinding(slot, replica.Id, out var groups), Is.True);
        Assert.That(groups.Secondary && !groups.Primary, Is.True);
        using var malformed = ItemSnapshotCodec.Encode(host.PlayerSession);
        using var equipmentRows = malformed[8].AsGodotArray();
        using var row = equipmentRows[slot].AsGodotArray();
        row[3] = 40.5;
        Assert.That(ItemSnapshotCodec.Apply(malformed, client.PlayerSession), Is.False);
        Assert.That(client.EquipmentController.EquipmentSnapshot.Slots[slot]!.ToolRuntimeState, Is.SameAs(replica.ToolRuntimeState));
    }

    [Test]
    public void PreToolDefaultLayoutAppendsEmptyToolSlots()
    {
        var slots = new ItemEntity?[17];
        slots[16] = new(ItemEntityId.Create(), GameplayDefinitions.Current.Items.GetById("basic_scanner"), 1);
        var state = new ItemContainerState(new ItemContainerId(1), 3, 0, slots);
        var migrated = EquipmentRestoration.MigrateLegacyDefaultLayout(state, EquipmentSlotDefinition.Defaults);
        Assert.That(migrated.Slots.Count, Is.EqualTo(27));
        Assert.That(migrated.Slots[16]!.Id, Is.EqualTo(slots[16]!.Id));
        for (var i = 17; i < migrated.Slots.Count; i++) Assert.That(migrated.Slots[i], Is.Null);
        Assert.That(migrated.Revision, Is.EqualTo(3));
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
