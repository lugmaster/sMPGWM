using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.EquipmentSystem;

[Category("Godot")]
public sealed class WeaponGroupTests
{
    [TestCase(true, false, false, true)]
    [TestCase(false, true, true, false)]
    [TestCase(true, true, false, false)]
    public void NewArchetypeUsesAFreeGroupAndCannotJoinAnIncompatibleGroup(
        bool primary, bool secondary, bool newPrimary, bool newSecondary)
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var first = Equip(inventory, equipment, "vulcan_mk1", "weapon_2");
        var firstSlot = equipment.FindSlot("weapon_2");
        equipment.SetWeaponGroups(firstSlot, first.Id, equipment.Revision, primary, secondary);
        var added = Equip(inventory, equipment, "laser_mk1", "weapon_1");
        var slot = equipment.FindSlot("weapon_1");
        var snapshot = equipment.EquipmentSnapshot;
        Assert.That(snapshot.WeaponGroupConfiguration.Bindings, Is.EqualTo(new[]
        {
            new WeaponGroupBinding(slot, added.Id, newPrimary, newSecondary),
            new WeaponGroupBinding(firstSlot, first.Id, primary, secondary)
        }));
        Assert.That(equipment.SetWeaponGroups(slot, added.Id, equipment.Revision, true, true),
            Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.Throws<ArgumentException>(() => equipment.ApplyWeaponGroupDefinition(["weapon_1", "weapon_2"], []));
        Assert.That(equipment.EquipmentSnapshot, Is.SameAs(snapshot));
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void MembershipRestoresBeforePublicationWithoutChangingItems(bool primary, bool secondary)
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var item = Equip(inventory, equipment, "vulcan_mk1", "weapon_1");
        var slot = equipment.FindSlot("weapon_1");
        var before = equipment.EquipmentSnapshot;
        Assert.That(before.WeaponGroupConfiguration.Bindings, Is.EqualTo(new[] { new WeaponGroupBinding(slot, item.Id, true, false) }));
        Assert.That(equipment.SetWeaponGroups(slot, item.Id, equipment.Revision, primary, secondary),
            Is.EqualTo(primary && !secondary ? TransferResult.NoChange : TransferResult.Success));
        Assert.That(equipment.EquipmentSnapshot.Slots[slot], Is.SameAs(item));
        Assert.That(inventory.ItemStore.GetItem(item.Id), Is.SameAs(item));
        Assert.That(before.WeaponGroupConfiguration.Bindings[0], Is.EqualTo(new WeaponGroupBinding(slot, item.Id, true, false)));
        var accepted = equipment.EquipmentSnapshot.WeaponGroupConfiguration;
        Assert.That(accepted.Bindings[0], Is.EqualTo(new WeaponGroupBinding(slot, item.Id, primary, secondary)));
        var state = inventory.ItemStore.Capture(equipment.ItemContainer);
        var slots = CopySlots(state);
        using var restored = new EquipmentController();
        var publications = 0;
        restored.Changed += snapshot =>
        {
            publications++;
            Assert.That(snapshot.WeaponGroupConfiguration.Bindings, Is.EqualTo(accepted.Bindings));
            Assert.That(snapshot.Revision, Is.EqualTo(state.Revision));
        };
        var install = restored.PrepareWeaponGroupConfirmation(slots, state.Revision, accepted, []);
        restored.ItemStore.Restore(new[] { new ItemContainerRestoration(restored.ItemContainer, state) }, install);
        Assert.That(publications, Is.EqualTo(1));
        Assert.That(restored.EquipmentSnapshot.WeaponGroupConfiguration.Bindings, Is.EqualTo(accepted.Bindings));
        Assert.That(restored.Revision, Is.EqualTo(state.Revision));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ManualAndUpgradeRemovalClearBindingsWithoutChangingItems(bool removeUpgrade)
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var fixture = Equip(inventory, equipment, "heavy_weapon_upgrade", "hightech_slot_1");
        var item = Equip(inventory, equipment, "hercules_mk1", "weapon_2");
        var slot = equipment.FindSlot("weapon_2");
        Assert.That(equipment.SetWeaponGroups(slot, item.Id, equipment.Revision, true, true), Is.EqualTo(TransferResult.Success));
        var before = equipment.EquipmentSnapshot;
        var source = removeUpgrade ? fixture : item;
        var sourceSlot = removeUpgrade ? equipment.FindSlot("hightech_slot_1") : slot;
        Assert.That(inventory.ItemStore.TransferItem(source.Id, new(equipment.ItemContainer.Id, sourceSlot),
            new(inventory.ItemContainer.Id, 0), equipment.Revision, inventory.Revision), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.EquipmentSnapshot.Slots[slot], Is.Null);
        Assert.That(equipment.EquipmentSnapshot.WeaponGroupConfiguration.Bindings, Is.Empty);
        Assert.That(inventory.ItemStore.GetItem(item.Id), Is.SameAs(item));
        Assert.That(before.WeaponGroupConfiguration.Bindings[0], Is.EqualTo(new WeaponGroupBinding(slot, item.Id, true, true)));
        Assert.That(equipment.SetWeaponGroups(slot, item.Id, before.Revision, true, true), Is.EqualTo(TransferResult.StaleRevision));
        Assert.That(equipment.SetWeaponGroups(slot, item.Id, equipment.Revision, true, true), Is.EqualTo(TransferResult.StaleEntity));
    }

    [Test]
    public void ReplacementAndReequippingUseDefaultsAndRejectOldIdentity()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var first = Equip(inventory, equipment, "vulcan_mk1", "weapon_1");
        var slot = equipment.FindSlot("weapon_1");
        Assert.That(equipment.SetWeaponGroups(slot, first.Id, equipment.Revision, false, true), Is.EqualTo(TransferResult.Success));
        var revision = equipment.Revision;
        var replacement = Equip(inventory, equipment, "vulcan_mk1", "weapon_1");
        Assert.That(equipment.EquipmentSnapshot.WeaponGroupConfiguration.Bindings[0], Is.EqualTo(new WeaponGroupBinding(slot, replacement.Id, true, false)));
        Assert.That(inventory.ItemStore.GetItem(first.Id), Is.SameAs(first));
        Assert.That(equipment.SetWeaponGroups(slot, first.Id, revision, true, true), Is.EqualTo(TransferResult.StaleRevision));
        Assert.That(equipment.SetWeaponGroups(slot, first.Id, equipment.Revision, true, true), Is.EqualTo(TransferResult.StaleEntity));
        var location = inventory.ItemStore.GetLocation(first.Id);
        Assert.That(inventory.ItemStore.TransferItem(first.Id, location, new(equipment.ItemContainer.Id, slot),
            inventory.Revision, equipment.Revision, replacement.Id), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.EquipmentSnapshot.WeaponGroupConfiguration.Bindings[0], Is.EqualTo(new WeaponGroupBinding(slot, first.Id, true, false)));
        Assert.That(equipment.EquipmentSnapshot.Slots[slot], Is.SameAs(first));
    }

    [Test]
    public void IdenticalWeaponsAreIndependentAndEmptyGroupsAreCompleteConfiguration()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var first = Equip(inventory, equipment, "vulcan_mk1", "weapon_1");
        var second = Equip(inventory, equipment, "vulcan_mk1", "weapon_2");
        var firstSlot = equipment.FindSlot("weapon_1");
        var secondSlot = equipment.FindSlot("weapon_2");
        Assert.That(equipment.SetWeaponGroups(firstSlot, first.Id, equipment.Revision, false, true), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.EquipmentSnapshot.WeaponGroupConfiguration.Bindings, Is.EqualTo(new[]
        {
            new WeaponGroupBinding(firstSlot, first.Id, false, true),
            new WeaponGroupBinding(secondSlot, second.Id, true, false)
        }));
        equipment.ApplyWeaponGroupDefinition([], []);
        Assert.That(equipment.EquipmentSnapshot.WeaponGroupConfiguration.Bindings, Is.EqualTo(new[]
        {
            new WeaponGroupBinding(firstSlot, first.Id, false, false),
            new WeaponGroupBinding(secondSlot, second.Id, false, false)
        }));
        var revision = equipment.Revision;
        equipment.ApplyWeaponGroupDefinition([], []);
        Assert.That(equipment.Revision, Is.EqualTo(revision));
    }

    [Test]
    public void InvalidOrConflictingConfigurationCannotChangeEquipment()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var item = Equip(inventory, equipment, "vulcan_mk1", "weapon_1");
        var slot = equipment.FindSlot("weapon_1");
        var before = equipment.EquipmentSnapshot;
        var slots = CopySlots(inventory.ItemStore.Capture(equipment.ItemContainer));
        var invalid = new[]
        {
            WeaponGroupConfiguration.Empty,
            new WeaponGroupConfiguration(new[] { new WeaponGroupBinding(slot, ItemEntityId.Create(), true, false) }),
            new WeaponGroupConfiguration(new[] { new WeaponGroupBinding(slot + 1, item.Id, true, false) })
        };
        foreach (var groups in invalid)
            Assert.Throws<ArgumentException>(() => equipment.PrepareWeaponGroupConfirmation(slots, equipment.Revision + 1, groups, []));
        Assert.Throws<ArgumentException>(() => new WeaponGroupConfiguration(new[]
        {
            new WeaponGroupBinding(slot, item.Id, true, false),
            new WeaponGroupBinding(slot, item.Id, false, true)
        }));
        var conflicting = new WeaponGroupConfiguration(new[] { new WeaponGroupBinding(slot, item.Id, false, true) });
        Assert.Throws<ArgumentException>(() => equipment.PrepareWeaponGroupConfirmation(slots, equipment.Revision, conflicting, []));
        Assert.That(equipment.EquipmentSnapshot, Is.SameAs(before));
        Assert.That(equipment.EquipmentSnapshot.Slots[slot], Is.SameAs(item));
    }

    [Test]
    public void FailedLoadoutPreparationPreservesEquipmentAndMembershipWithoutPublication()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var fixture = Equip(inventory, equipment, "heavy_weapon_upgrade", "hightech_slot_1");
        var item = Equip(inventory, equipment, "hercules_mk1", "weapon_2");
        var slot = equipment.FindSlot("weapon_2");
        Assert.That(equipment.SetWeaponGroups(slot, item.Id, equipment.Revision, false, true), Is.EqualTo(TransferResult.Success));
        var before = equipment.EquipmentSnapshot;
        var inventoryBefore = inventory.InventorySnapshot;
        var publications = 0;
        equipment.Changed += _ => publications++;
        equipment.PrepareShipChange = _ => throw new InvalidOperationException("Rejected loadout preparation");
        try
        {
            var fixtureSlot = equipment.FindSlot("hightech_slot_1");
            Assert.That(inventory.ItemStore.TransferItem(fixture.Id, new(equipment.ItemContainer.Id, fixtureSlot),
                new(inventory.ItemContainer.Id, 0), equipment.Revision, inventory.Revision), Is.EqualTo(TransferResult.IncompatiblePlacement));
        }
        finally
        {
            equipment.PrepareShipChange = null;
        }
        Assert.That(publications, Is.Zero);
        Assert.That(equipment.EquipmentSnapshot, Is.SameAs(before));
        Assert.That(inventory.InventorySnapshot, Is.SameAs(inventoryBefore));
        Assert.That(equipment.EquipmentSnapshot.WeaponGroupConfiguration, Is.SameAs(before.WeaponGroupConfiguration));
        Assert.That(equipment.EquipmentSnapshot.WeaponGroupConfiguration.Bindings[0], Is.EqualTo(new WeaponGroupBinding(slot, item.Id, false, true)));
        Assert.That(equipment.EquipmentSnapshot.Slots[slot], Is.SameAs(item));
        Assert.That(inventory.ItemStore.GetLocation(item.Id), Is.EqualTo(new ItemLocation(equipment.ItemContainer.Id, slot)));
    }

    private static ItemEntity?[] CopySlots(ItemContainerState state)
    {
        var slots = new ItemEntity?[state.Slots.Count];
        for (var i = 0; i < slots.Length; i++) slots[i] = state.Slots[i];
        return slots;
    }

    private static ItemEntity Equip(InventoryController inventory, EquipmentController equipment, string definition, string key)
    {
        Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, definition, 1), Is.EqualTo(InventoryResult.Success));
        var slot = equipment.FindSlot(key);
        for (var i = 0; i < inventory.ItemContainer.Entities.Length; i++)
        {
            if (inventory.ItemContainer.Entities[i] is not { } item || item.DefinitionId != definition) continue;
            Assert.That(inventory.ItemStore.TransferItem(item.Id, new(inventory.ItemContainer.Id, i),
                new(equipment.ItemContainer.Id, slot), inventory.Revision, equipment.Revision, equipment.EquipmentSnapshot.Slots[slot]?.Id), Is.EqualTo(TransferResult.Success));
            return item;
        }
        throw new AssertionException("Missing item");
    }
}
