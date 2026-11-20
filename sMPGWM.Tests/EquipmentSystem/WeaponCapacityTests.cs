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
        Assert.That(Equip(inventory, equipment, Add(inventory, "basic_weapon_fixture"), "weapon_fixture"), Is.EqualTo(TransferResult.Success));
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
        Assert.That(state.Rounds, Is.EqualTo(59));
        Assert.That(state.NextEligibleTick, Is.EqualTo(4));
    }

    [TestCase("light_weapon", 1)]
    [TestCase("medium_weapon", 2)]
    [TestCase("heavy_weapon", 3)]
    public void WeaponCostsAreWeighted(string category, int cost)
    {
        Assert.That(WeaponSlotPolicy.GetCost(category), Is.EqualTo(cost));
    }

    [Test]
    public void WeaponsRequireFixtureAndRejectedMovesLeaveStateUnchanged()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var weapon = Add(inventory, "vulcan_mk1");
        var before = inventory.InventorySnapshot;
        Assert.That(Equip(inventory, equipment, weapon, "weapon_1"), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(inventory.InventorySnapshot, Is.SameAs(before));
        Assert.That(equipment.EquipmentSnapshot.MaxWeaponSlots, Is.Zero);
        Assert.That(equipment.EquipmentSnapshot.UsedWeaponSlots, Is.Zero);
        var fixture = Add(inventory, "basic_weapon_fixture");
        Assert.That(Equip(inventory, equipment, fixture, "weapon_fixture"), Is.EqualTo(TransferResult.Success));
        Assert.That(Equip(inventory, equipment, weapon, "weapon_1"), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.EquipmentSnapshot.MaxWeaponSlots, Is.EqualTo(3));
        Assert.That(equipment.EquipmentSnapshot.UsedWeaponSlots, Is.EqualTo(1));
        Assert.That(equipment.EquipmentSnapshot.FreeWeaponSlots, Is.EqualTo(2));
    }

    [TestCase("vulcan_mk1", 3, 0)]
    [TestCase("mock_standard_medium_weapon", 1, 1)]
    [TestCase("mock_standard_heavy_weapon", 1, 0)]
    public void BasicFixtureRejectsNextWeaponWhenRemainingCapacityIsInsufficient(string definition, int count, int free)
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        Assert.That(Equip(inventory, equipment, Add(inventory, "basic_weapon_fixture"), "weapon_fixture"), Is.EqualTo(TransferResult.Success));
        for (var i = 1; i <= count; i++)
            Assert.That(Equip(inventory, equipment, Add(inventory, definition), "weapon_" + i), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.EquipmentSnapshot.MaxWeaponSlots, Is.EqualTo(3));
        Assert.That(equipment.EquipmentSnapshot.FreeWeaponSlots, Is.EqualTo(free));
        var extra = Add(inventory, definition);
        var before = equipment.EquipmentSnapshot;
        Assert.That(Equip(inventory, equipment, extra, "weapon_" + (count + 1)), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(equipment.EquipmentSnapshot, Is.SameAs(before));
        Assert.That(inventory.ItemStore.GetLocation(extra.Id).ContainerId, Is.EqualTo(inventory.ItemContainer.Id));
    }

    [TestCase("light_weapon", 9)]
    [TestCase("heavy_weapon", 3)]
    public void AdvancedFixtureAcceptsExactlyNineCapacity(string category, int count)
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        Assert.That(Equip(inventory, equipment, Add(inventory, "advanced_weapon_fixture"), "weapon_fixture"), Is.EqualTo(TransferResult.Success));
        for (var i = 1; i <= count; i++)
            Assert.That(Equip(inventory, equipment, Add(inventory, category == "light_weapon" ? "vulcan_mk1" : "mock_standard_" + category), "weapon_" + i), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.EquipmentSnapshot.MaxWeaponSlots, Is.EqualTo(9));
        Assert.That(equipment.EquipmentSnapshot.UsedWeaponSlots, Is.EqualTo(9));
        Assert.That(equipment.EquipmentSnapshot.FreeWeaponSlots, Is.Zero);
        var extra = Add(inventory, "mock_standard_heavy_weapon");
        var before = equipment.EquipmentSnapshot;
        Assert.That(Equip(inventory, equipment, extra, count == 9 ? "weapon_1" : "weapon_4"), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(equipment.EquipmentSnapshot, Is.SameAs(before));
    }

    [Test]
    public void MixedSwapsAndReorderingAccountForOutgoingWeapon()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var fixture = AddFixture(inventory, 6);
        Assert.That(Equip(inventory, equipment, fixture, "weapon_fixture"), Is.EqualTo(TransferResult.Success));
        var light = Add(inventory, "vulcan_mk1");
        var medium = Add(inventory, "mock_standard_medium_weapon");
        var heavy = Add(inventory, "mock_standard_heavy_weapon");
        Assert.That(Equip(inventory, equipment, light, "weapon_1"), Is.EqualTo(TransferResult.Success));
        Assert.That(Equip(inventory, equipment, medium, "weapon_2"), Is.EqualTo(TransferResult.Success));
        Assert.That(Equip(inventory, equipment, heavy, "weapon_3"), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.EquipmentSnapshot.FreeWeaponSlots, Is.Zero);
        var replacement = Add(inventory, "vulcan_mk1");
        Assert.That(Equip(inventory, equipment, replacement, "weapon_3"), Is.EqualTo(TransferResult.Success));
        Assert.That(inventory.ItemStore.GetLocation(heavy.Id).ContainerId, Is.EqualTo(inventory.ItemContainer.Id));
        Assert.That(equipment.EquipmentSnapshot.UsedWeaponSlots, Is.EqualTo(4));
        Assert.That(Move(inventory.ItemStore, equipment.ItemContainer, equipment.FindSlot("weapon_1"), equipment.ItemContainer, equipment.FindSlot("weapon_2")), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.EquipmentSnapshot.Slots[equipment.FindSlot("weapon_1")]!.Id, Is.EqualTo(medium.Id));
        Assert.That(equipment.EquipmentSnapshot.UsedWeaponSlots, Is.EqualTo(4));
        Assert.That(Equip(inventory, equipment, heavy, "weapon_4"), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(Equip(inventory, equipment, heavy, "weapon_2"), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.EquipmentSnapshot.UsedWeaponSlots, Is.EqualTo(6));
    }

    [Test]
    public void RemovingFixtureReturnsWeaponsAtomicallyAndGrowsInventory()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var fixture = Add(inventory, "advanced_weapon_fixture");
        Assert.That(Equip(inventory, equipment, fixture, "weapon_fixture"), Is.EqualTo(TransferResult.Success));
        var weapons = new[] { Add(inventory, "vulcan_mk1"), Add(inventory, "mock_standard_medium_weapon"), Add(inventory, "mock_standard_heavy_weapon") };
        for (var i = 0; i < weapons.Length; i++)
            Assert.That(Equip(inventory, equipment, weapons[i], "weapon_" + (i + 1)), Is.EqualTo(TransferResult.Success));
        Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, "ion_thruster", 127), Is.EqualTo(InventoryResult.Success));
        var inventoryBefore = inventory.InventorySnapshot;
        var equipmentBefore = equipment.EquipmentSnapshot;
        var source = new ItemLocation(equipment.ItemContainer.Id, equipment.FindSlot("weapon_fixture"));
        var destination = new ItemLocation(inventory.ItemContainer.Id, 127);
        Assert.That(inventory.ItemStore.TransferItem(fixture.Id, source, destination, equipment.Revision, inventory.Revision, commit: false), Is.EqualTo(TransferResult.Success));
        Assert.That(inventory.InventorySnapshot, Is.SameAs(inventoryBefore));
        Assert.That(equipment.EquipmentSnapshot, Is.SameAs(equipmentBefore));
        var notifications = 0;
        void Observe()
        {
            notifications++;
            Assert.That(equipment.EquipmentSnapshot.MaxWeaponSlots, Is.Zero);
            Assert.That(equipment.EquipmentSnapshot.UsedWeaponSlots, Is.Zero);
            Assert.That(inventory.InventorySnapshot.Occupied, Has.Count.EqualTo(131));
            Assert.That(inventory.Capacity, Is.EqualTo(192));
            foreach (var weapon in weapons)
                Assert.That(inventory.ItemStore.GetLocation(weapon.Id).ContainerId, Is.EqualTo(inventory.ItemContainer.Id));
        }
        inventory.Changed += _ => Observe();
        equipment.Changed += _ => Observe();
        Assert.That(inventory.ItemStore.TransferItem(fixture.Id, source, destination, equipment.Revision, inventory.Revision), Is.EqualTo(TransferResult.Success));
        Assert.That(notifications, Is.EqualTo(2));
        Assert.That(inventory.Revision, Is.EqualTo(inventoryBefore.Revision + 1));
        Assert.That(equipment.Revision, Is.EqualTo(equipmentBefore.Revision + 1));
    }

    [Test]
    public void SmallerFixtureReturnsHighestOccupiedWeaponFirst()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        Assert.That(Equip(inventory, equipment, Add(inventory, "advanced_weapon_fixture"), "weapon_fixture"), Is.EqualTo(TransferResult.Success));
        var light = Add(inventory, "vulcan_mk1");
        var medium = Add(inventory, "mock_standard_medium_weapon");
        var heavy = Add(inventory, "mock_standard_heavy_weapon");
        Assert.That(Equip(inventory, equipment, light, "weapon_1"), Is.EqualTo(TransferResult.Success));
        Assert.That(Equip(inventory, equipment, medium, "weapon_5"), Is.EqualTo(TransferResult.Success));
        Assert.That(Equip(inventory, equipment, heavy, "weapon_9"), Is.EqualTo(TransferResult.Success));
        Assert.That(Equip(inventory, equipment, Add(inventory, "basic_weapon_fixture"), "weapon_fixture"), Is.EqualTo(TransferResult.Success));
        Assert.That(equipment.EquipmentSnapshot.MaxWeaponSlots, Is.EqualTo(3));
        Assert.That(equipment.EquipmentSnapshot.UsedWeaponSlots, Is.EqualTo(3));
        Assert.That(equipment.EquipmentSnapshot.Slots[equipment.FindSlot("weapon_1")]!.Id, Is.EqualTo(light.Id));
        Assert.That(equipment.EquipmentSnapshot.Slots[equipment.FindSlot("weapon_5")]!.Id, Is.EqualTo(medium.Id));
        Assert.That(equipment.EquipmentSnapshot.Slots[equipment.FindSlot("weapon_9")], Is.Null);
        Assert.That(inventory.ItemStore.GetLocation(heavy.Id).ContainerId, Is.EqualTo(inventory.ItemContainer.Id));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void InvalidConfirmedAndRestoredLoadoutsAreRejected(bool includeFixture)
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var slots = new ItemEntity?[equipment.Definitions.Count];
        if (includeFixture)
            slots[equipment.FindSlot("weapon_fixture")] = new(ItemEntityId.Create(), GameplayDefinitions.Current.Items.GetById("basic_weapon_fixture"), 1);
        for (var i = 1; i <= (includeFixture ? 2 : 1); i++)
            slots[equipment.FindSlot("weapon_" + i)] = new(ItemEntityId.Create(), GameplayDefinitions.Current.Items.GetById("mock_standard_heavy_weapon"), 1);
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

    private static ItemEntity AddFixture(InventoryController inventory, int capacity)
    {
        var definition = (WeaponFixtureItemDefinition)GameplayDefinitions.Current.Items.GetById("basic_weapon_fixture") with
        {
            WeaponSlots = capacity, Mass = 1
        };
        var fixture = new ItemEntity(ItemEntityId.Create(), definition, 1);
        var slots = (ItemEntity?[])inventory.ItemContainer.Entities.Clone();
        for (var i = 0; i < slots.Length; i++)
        {
            if (slots[i] != null) continue;
            slots[i] = fixture;
            Assert.That(inventory.ItemStore.Confirm(new[] { new ItemContainerConfirmation(inventory.ItemContainer, slots, inventory.Revision + 1) }), Is.True);
            return fixture;
        }
        throw new InvalidOperationException("Missing fixture space.");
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
