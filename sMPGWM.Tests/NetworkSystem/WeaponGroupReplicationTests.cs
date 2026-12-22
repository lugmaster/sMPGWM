using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class WeaponGroupReplicationTests
{
    [Test]
    public void MixedArchetypesCannotBeGroupedByAnIncomingSnapshot()
    {
        using var host = new ShipItemTestContext();
        using var client = new ShipItemTestContext();
        Equip(host, "vulcan_mk1", "weapon_1");
        Equip(host, "laser_mk1", "weapon_2");
        using var snapshot = ItemSnapshotCodec.Encode(host.PlayerSession);
        var before = client.EquipmentController.EquipmentSnapshot;
        using var groups = snapshot[9].AsGodotArray()[0].AsGodotArray();
        groups[1].AsGodotArray()[2] = true;
        Assert.That(ItemSnapshotCodec.Apply(snapshot, client.PlayerSession), Is.False);
        Assert.That(client.EquipmentController.EquipmentSnapshot, Is.SameAs(before));
    }

    [Test]
    public void ReloadOnlyBaselineAdvancesStateAndDelayedBaselineCannotUndoIt()
    {
        using var host = new ShipItemTestContext();
        using var client = new ShipItemTestContext();
        var weapon = Equip(host, "vulcan_mk1", "weapon_1");
        var slot = host.EquipmentController.FindSlot("weapon_1");
        weapon.WeaponRuntimeState!.TryAccept(0, 15, true);
        using var beforeReload = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(beforeReload, client.PlayerSession), Is.True);
        weapon.WeaponRuntimeState.TryStartReload(1);
        using var reloading = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(reloading, client.PlayerSession), Is.True);
        var state = client.EquipmentController.EquipmentSnapshot.Slots[slot]!.WeaponRuntimeState!;
        Assert.That(state.IsReloading, Is.True);
        Assert.That(state.Rounds, Is.EqualTo(state.Capacity - 1));
        Assert.That(state.ReloadDeadlineTick, Is.EqualTo(91));
        Assert.That(ItemSnapshotCodec.Apply(beforeReload, client.PlayerSession), Is.True);
        Assert.That(client.EquipmentController.EquipmentSnapshot.Slots[slot]!.WeaponRuntimeState, Is.SameAs(state));
        weapon.WeaponRuntimeState.CompleteReload(91);
        using var completed = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(completed, client.PlayerSession), Is.True);
        Assert.That(ItemSnapshotCodec.Apply(reloading, client.PlayerSession), Is.True);
        state = client.EquipmentController.EquipmentSnapshot.Slots[slot]!.WeaponRuntimeState!;
        Assert.That(state.Rounds, Is.EqualTo(state.Capacity));
        Assert.That(state.IsReloading, Is.False);
        Assert.That(state.Sequence, Is.EqualTo(1));
    }

    [Test]
    public void SameRevisionConflictingSupplyRejectsWholeSnapshot()
    {
        using var host = new ShipItemTestContext();
        using var client = new ShipItemTestContext();
        Equip(host, "vulcan_mk1", "weapon_1");
        var slot = host.EquipmentController.FindSlot("weapon_1");
        using var snapshot = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(snapshot, client.PlayerSession), Is.True);
        var state = client.EquipmentController.EquipmentSnapshot.Slots[slot]!.WeaponRuntimeState!;
        snapshot[8].AsGodotArray()[slot].AsGodotArray()[7] = state.Capacity - 1;
        Assert.That(ItemSnapshotCodec.Apply(snapshot, client.PlayerSession), Is.False);
        Assert.That(client.EquipmentController.EquipmentSnapshot.Slots[slot]!.WeaponRuntimeState!.Rounds, Is.EqualTo(state.Capacity));
    }

    [Test]
    public void HigherSupplyRevisionCannotRewindAcceptedCadence()
    {
        using var host = new ShipItemTestContext();
        using var client = new ShipItemTestContext();
        var weapon = Equip(host, "vulcan_mk1", "weapon_1");
        weapon.WeaponRuntimeState!.TryAccept(0, 15, true);
        var slot = host.EquipmentController.FindSlot("weapon_1");
        using var snapshot = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(snapshot, client.PlayerSession), Is.True);
        var row = snapshot[8].AsGodotArray()[slot].AsGodotArray();
        row[3] = 0.0; row[4] = 0L; row[5] = -1L; row[6] = 3L;
        Assert.That(ItemSnapshotCodec.Apply(snapshot, client.PlayerSession), Is.False);
        Assert.That(client.EquipmentController.EquipmentSnapshot.Slots[slot]!.WeaponRuntimeState!.Sequence, Is.EqualTo(1));
    }

    [Test]
    public void OwnerBaselineRestoresCadenceWithoutChangingEquipmentRevisionAndRejectsMalformedStateAtomically()
    {
        using var host = new ShipItemTestContext();
        using var client = new ShipItemTestContext();
        var weapon = Equip(host, "vulcan_mk1", "weapon_1");
        var slot = host.EquipmentController.FindSlot("weapon_1");
        using var initial = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(initial, client.PlayerSession), Is.True);
        var revision = host.EquipmentController.Revision;
        Assert.That(weapon.WeaponRuntimeState!.TryAccept(100, 15, true), Is.True);
        using var updated = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(updated, client.PlayerSession), Is.True);
        var replica = client.EquipmentController.EquipmentSnapshot.Slots[slot]!.WeaponRuntimeState!;
        Assert.That(replica.Sequence, Is.EqualTo(1));
        Assert.That(replica.NextEligibleTick, Is.EqualTo(104));
        Assert.That(replica.LastAcceptedTick, Is.EqualTo(100));
        Assert.That(client.EquipmentController.Revision, Is.EqualTo(revision));
        using var malformed = ItemSnapshotCodec.Encode(host.PlayerSession);
        malformed[8].AsGodotArray()[slot].AsGodotArray()[3] = double.NaN;
        Assert.That(ItemSnapshotCodec.Apply(malformed, client.PlayerSession), Is.False);
        Assert.That(client.EquipmentController.EquipmentSnapshot.Slots[slot]!.WeaponRuntimeState, Is.SameAs(replica));
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void OwnerSnapshotSeparatesGroupConfigurationAndPublishesAcceptedMembership(bool primary, bool secondary)
    {
        using var host = new ShipItemTestContext();
        using var client = new ShipItemTestContext();
        var weapon = Equip(host, "vulcan_mk1", "weapon_1");
        var slot = host.EquipmentController.FindSlot("weapon_1");
        Assert.That(host.ItemStore.CreateItems(host.InventoryController.ItemContainer, "lithium_ore", 7), Is.EqualTo(InventoryResult.Success));
        Assert.That(host.EquipmentController.SetWeaponGroups(slot, weapon.Id, host.EquipmentController.Revision, primary, secondary),
            Is.AnyOf(TransferResult.Success, TransferResult.NoChange));
        using var payload = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(payload.Count, Is.EqualTo(10));
        AssertItemRowsHaveNoGroupFields(payload[7].AsGodotArray());
        AssertItemRowsHaveNoGroupFields(payload[8].AsGodotArray());
        using var groups = payload[9].AsGodotArray()[0].AsGodotArray();
        Assert.That(groups.Count, Is.EqualTo(1));
        var group = groups[0].AsGodotArray();
        Assert.That(group.Count, Is.EqualTo(4));
        Assert.That(group[0].AsInt32(), Is.EqualTo(slot));
        Assert.That(group[1].AsInt64(), Is.EqualTo((long)weapon.Id.Value));
        Assert.That(group[2].AsBool(), Is.EqualTo(primary));
        Assert.That(group[3].AsBool(), Is.EqualTo(secondary));
        var published = 0;
        client.EquipmentController.Changed += snapshot =>
        {
            Assert.That(snapshot.WeaponGroupConfiguration.TryGetBinding(slot, weapon.Id, out var binding), Is.True);
            Assert.That(binding.Primary, Is.EqualTo(primary));
            Assert.That(binding.Secondary, Is.EqualTo(secondary));
            published++;
        };
        Assert.That(ItemSnapshotCodec.Apply(payload, client.PlayerSession), Is.True);
        Assert.That(published, Is.EqualTo(1));
        Assert.That(client.EquipmentController.EquipmentSnapshot.WeaponGroupConfiguration.Bindings, Is.EqualTo(host.EquipmentController.EquipmentSnapshot.WeaponGroupConfiguration.Bindings));
        Assert.That(client.EquipmentController.Revision, Is.EqualTo(host.EquipmentController.Revision));
        Assert.That(ItemSnapshotCodec.Apply(payload, client.PlayerSession), Is.True);
        Assert.That(client.EquipmentController.EquipmentSnapshot.WeaponGroupConfiguration.Bindings, Is.EqualTo(host.EquipmentController.EquipmentSnapshot.WeaponGroupConfiguration.Bindings));
    }

    [Test]
    public void IdenticalEquippedWeaponsRetainIndependentBindings()
    {
        using var host = new ShipItemTestContext();
        using var client = new ShipItemTestContext();
        for (var i = 0; i < 2; i++)
        {
            var key = "weapon_" + (i + 1);
            var item = Equip(host, "vulcan_mk1", key);
            Assert.That(host.EquipmentController.SetWeaponGroups(host.EquipmentController.FindSlot(key), item.Id, host.EquipmentController.Revision,
                (i & 1) != 0, (i & 2) != 0), Is.AnyOf(TransferResult.Success, TransferResult.NoChange));
        }
        using var payload = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(payload, client.PlayerSession), Is.True);
        Assert.That(client.EquipmentController.EquipmentSnapshot.WeaponGroupConfiguration.Bindings.Count, Is.EqualTo(2));
        Assert.That(client.EquipmentController.EquipmentSnapshot.MaxWeaponSlots, Is.EqualTo(2));
        Assert.That(client.EquipmentController.EquipmentSnapshot.UsedWeaponSlots, Is.EqualTo(2));
        Assert.That(client.EquipmentController.EquipmentSnapshot.WeaponGroupConfiguration.Bindings, Is.EqualTo(host.EquipmentController.EquipmentSnapshot.WeaponGroupConfiguration.Bindings));
    }

    [TestCase("missing-field")]
    [TestCase("missing-binding")]
    [TestCase("wrong-item")]
    [TestCase("empty-slot")]
    [TestCase("duplicate-binding")]
    [TestCase("invalid-flag")]
    [TestCase("truncated-binding")]
    public void InvalidConfigurationDoesNotMutateItemsRevisionsOrPublish(string invalid)
    {
        using var host = new ShipItemTestContext();
        using var client = new ShipItemTestContext();
        var weapon = Equip(host, "vulcan_mk1", "weapon_1");
        using var initial = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(initial, client.PlayerSession), Is.True);
        var equipmentBefore = client.EquipmentController.EquipmentSnapshot;
        var inventoryBefore = client.InventoryController.InventorySnapshot;
        var published = 0;
        client.EquipmentController.Changed += _ => published++;
        client.InventoryController.Changed += _ => published++;
        Assert.That(host.EquipmentController.SetWeaponGroups(host.EquipmentController.FindSlot("weapon_1"), weapon.Id,
            host.EquipmentController.Revision, true, true), Is.EqualTo(TransferResult.Success));
        Assert.That(host.ItemStore.CreateItems(host.InventoryController.ItemContainer, "lithium_ore", 7), Is.EqualTo(InventoryResult.Success));
        using var malformed = ItemSnapshotCodec.Encode(host.PlayerSession);
        using var groups = malformed[9].AsGodotArray()[0].AsGodotArray();
        var group = groups[0].AsGodotArray();
        switch (invalid)
        {
            case "missing-field": malformed.RemoveAt(9); break;
            case "missing-binding": groups.Clear(); break;
            case "wrong-item": group[1] = (long)weapon.Id.Value + 1; break;
            case "empty-slot": group[0] = host.EquipmentController.FindSlot("weapon_2"); break;
            case "duplicate-binding": groups.Add(group.Duplicate()); break;
            case "invalid-flag": group[2] = 1; break;
            case "truncated-binding": group.RemoveAt(3); break;
        }
        Assert.That(ItemSnapshotCodec.Apply(malformed, client.PlayerSession), Is.False);
        Assert.That(client.EquipmentController.EquipmentSnapshot, Is.SameAs(equipmentBefore));
        Assert.That(client.InventoryController.InventorySnapshot, Is.SameAs(inventoryBefore));
        Assert.That(client.EquipmentController.Revision, Is.EqualTo(equipmentBefore.Revision));
        Assert.That(client.InventoryController.Revision, Is.EqualTo(inventoryBefore.Revision));
        Assert.That(published, Is.Zero);
        using var valid = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(valid, client.PlayerSession), Is.True);
    }

    private static void AssertItemRowsHaveNoGroupFields(Array rows)
    {
        foreach (var value in rows)
        {
            var row = value.AsGodotArray();
            Assert.That(row.Count, Is.AnyOf(0, ItemSnapshotCodec.SlotFields));
        }
    }

    private static ItemEntity Equip(ShipItemTestContext context, string definition, string key)
    {
        Assert.That(context.ItemStore.CreateItems(context.InventoryController.ItemContainer, definition, 1), Is.EqualTo(InventoryResult.Success));
        for (var i = 0; i < context.InventoryController.ItemContainer.Entities.Length; i++)
        {
            if (context.InventoryController.ItemContainer.Entities[i] is not { } item || item.DefinitionId != definition) continue;
            Assert.That(context.ItemStore.TransferItem(item.Id, new(context.InventoryController.ItemContainer.Id, i),
                new(context.EquipmentController.ItemContainer.Id, context.EquipmentController.FindSlot(key)), context.InventoryController.Revision,
                context.EquipmentController.Revision), Is.EqualTo(TransferResult.Success));
            return item;
        }
        throw new InvalidOperationException("Missing created item.");
    }
}
