using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.EquipmentSystem;

[Category("Godot")]
public sealed class WeaponCapacityTests
{
    [Test]
    public void TransferPreviewPreservesReloadAndCommittedUnequipCancelsBeforePublication()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var weapon = Add(inventory, "vulcan_mk1");
        Assert.That(Equip(inventory, equipment, weapon, "weapon_1"), Is.EqualTo(TransferResult.Success));
        var state = weapon.WeaponRuntimeState!;
        Assert.That(state.TryAccept(0, 15, true), Is.True);
        Assert.That(state.TryStartReload(1), Is.True);
        var source = inventory.ItemStore.GetLocation(weapon.Id);
        var destination = new ItemLocation(inventory.ItemContainer.Id, 0);
        var revision = state.Revision;
        Assert.That(inventory.ItemStore.TransferItem(weapon.Id, source, destination, equipment.Revision, inventory.Revision, commit: false),
            Is.EqualTo(TransferResult.Success));
        Assert.That(state.IsReloading, Is.True);
        Assert.That(state.Revision, Is.EqualTo(revision));
        equipment.Changed += _ => Assert.That(state.IsReloading, Is.False);
        Assert.That(inventory.ItemStore.TransferItem(weapon.Id, source, destination, equipment.Revision, inventory.Revision),
            Is.EqualTo(TransferResult.Success));
        Assert.That(state.IsReloading, Is.False);
        Assert.That(state.Rounds, Is.EqualTo(state.Capacity - 1));
        Assert.That(state.NextEligibleTick, Is.EqualTo(4));
    }

    [Test]
    public void UpgradingTheSecondMountAllowsHeavyWeaponsOnlyThere()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var heavy = Add(inventory, "hercules_mk1");
        var medium = Add(inventory, "plasma_mk1");
        var light = Add(inventory, "vulcan_mk1");
        var before = equipment.EquipmentSnapshot;
        Assert.That(Equip(inventory, equipment, heavy, "weapon_1"), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(Equip(inventory, equipment, medium, "weapon_2"), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(equipment.EquipmentSnapshot, Is.SameAs(before));
        Assert.That(Equip(inventory, equipment, light, "weapon_2"), Is.EqualTo(TransferResult.Success));
        Assert.That(Equip(inventory, equipment, medium, "weapon_1"), Is.EqualTo(TransferResult.Success));
        Assert.That(Equip(inventory, equipment, Add(inventory, "heavy_weapon_upgrade"), "hightech_slot_2"), Is.EqualTo(TransferResult.Success));
        Assert.That(Equip(inventory, equipment, heavy, "weapon_1"), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(Equip(inventory, equipment, heavy, "weapon_2"), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.EquipmentSnapshot.MaxWeaponSlots, Is.EqualTo(2));
        Assert.That(inventory.ItemStore.GetLocation(light.Id).ContainerId, Is.EqualTo(inventory.ItemContainer.Id));
    }

    [TestCase("vulcan_mk1", false)]
    [TestCase("plasma_mk1", true)]
    [TestCase("hercules_mk1", true)]
    public void DowngradeReturnsOnlyOversizedWeaponBeforePublishing(string id, bool returned)
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        Assert.That(Equip(inventory, equipment, Add(inventory, "heavy_weapon_upgrade"), "hightech_slot_1"), Is.EqualTo(TransferResult.Success));
        var medium = Add(inventory, "plasma_mk1");
        Assert.That(Equip(inventory, equipment, medium, "weapon_1"), Is.EqualTo(TransferResult.Success));
        var other = Add(inventory, id);
        Assert.That(Equip(inventory, equipment, other, "weapon_2"), Is.EqualTo(TransferResult.Success));
        var publications = 0;
        equipment.Changed += snapshot =>
        {
            publications++;
            Assert.That(snapshot.Slots[equipment.FindSlot("weapon_1")], Is.SameAs(medium));
            Assert.That(snapshot.Slots[equipment.FindSlot("weapon_2")], Is.SameAs(returned ? null : other));
            Assert.That(snapshot.WeaponGroupConfiguration.Bindings.Count, Is.EqualTo(returned ? 1 : 2));
            Assert.That(inventory.ItemStore.GetLocation(other.Id).ContainerId,
                Is.EqualTo(returned ? inventory.ItemContainer.Id : equipment.ItemContainer.Id));
        };
        Assert.That(Move(inventory.ItemStore, equipment.ItemContainer, equipment.FindSlot("hightech_slot_1"), inventory.ItemContainer, 0),
            Is.EqualTo(TransferResult.Success));
        Assert.That(publications, Is.EqualTo(1));
    }

    [Test]
    public void DuplicateModulesAndLossyDowngradesAreRejected()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        Assert.That(Equip(inventory, equipment, Add(inventory, "heavy_weapon_upgrade"), "hightech_slot_1"), Is.EqualTo(TransferResult.Success));
        Assert.That(Equip(inventory, equipment, Add(inventory, "heavy_weapon_upgrade"), "hightech_slot_2"), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(Equip(inventory, equipment, Add(inventory, "heavy_weapon_upgrade_mk2"), "hightech_slot_2"), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(Equip(inventory, equipment, Add(inventory, "cloaking_device"), "hightech_slot_2"), Is.EqualTo(TransferResult.Success));
        Assert.That(Equip(inventory, equipment, Add(inventory, "hercules_mk1"), "weapon_2"), Is.EqualTo(TransferResult.Success));
        var storage = inventory.ItemStore.CreateContainer(1);
        var before = equipment.EquipmentSnapshot;
        Assert.That(Move(inventory.ItemStore, equipment.ItemContainer, equipment.FindSlot("hightech_slot_1"), storage, 0),
            Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(equipment.EquipmentSnapshot, Is.SameAs(before));
        Assert.That(storage.Entities[0], Is.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void InvalidConfirmedAndRestoredLoadoutsAreRejected(bool includeUpgrade)
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var slots = new ItemEntity?[equipment.Definitions.Count];
        if (includeUpgrade)
            slots[equipment.FindSlot("hightech_slot_1")] = new(ItemEntityId.Create(), GameplayDefinitions.Current.Items.GetById("heavy_weapon_upgrade"), 1);
        for (var i = 1; i <= (includeUpgrade ? 2 : 1); i++)
            slots[equipment.FindSlot("weapon_" + i)] = new(ItemEntityId.Create(), GameplayDefinitions.Current.Items.GetById("hercules_mk1"), 1);
        var before = equipment.EquipmentSnapshot;
        Assert.That(inventory.ItemStore.Confirm(new[] { new ItemContainerConfirmation(equipment.ItemContainer, slots, 1) }), Is.False);
        Assert.That(equipment.EquipmentSnapshot, Is.SameAs(before));
        var state = new ItemContainerState(equipment.ItemContainer.Id, 1, 0, slots);
        Assert.Throws<ArgumentException>(() => inventory.ItemStore.Restore(new[] { new ItemContainerRestoration(equipment.ItemContainer, state) }));
        Assert.That(equipment.EquipmentSnapshot, Is.SameAs(before));
        Assert.That(inventory.InventorySnapshot.Occupied, Is.Empty);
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
        var source = inventory.ItemStore.GetLocation(item.Id);
        return Move(inventory.ItemStore, inventory.ItemContainer, source.SlotIndex, equipment.ItemContainer, equipment.FindSlot(key));
    }

    private static TransferResult Move(ItemStore store, ItemContainer source, int sourceIndex, ItemContainer destination, int destinationIndex)
    {
        return store.TransferItem(source.Entities[sourceIndex]!.Id, new(source.Id, sourceIndex), new(destination.Id, destinationIndex),
            source.Revision, destination.Revision, destination.Entities[destinationIndex]?.Id);
    }
}
