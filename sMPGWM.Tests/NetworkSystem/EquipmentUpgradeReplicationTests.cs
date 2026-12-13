using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class EquipmentUpgradeReplicationTests
{
    [Test]
    public void UpgradeReplacesExistingSupplyWithoutRefillingOrAllowingAnOlderSnapshotToUndoIt()
    {
        using var host = new ShipItemTestContext();
        using var replica = new ShipItemTestContext();
        var data = GameplayDefinitions.Current;
        var cargo = host.InventoryController.ItemContainer;
        Assert.That(host.ItemStore.CreateItems(cargo, "vulcan_mk2", 1), Is.EqualTo(InventoryResult.Success));
        Assert.That(host.ItemStore.CreateItems(cargo, "pale_cyan_shard", 1, "fractured"), Is.EqualTo(InventoryResult.Success));
        var weapon = cargo.Entities[0]!;
        Assert.That(weapon.WeaponRuntimeState!.TryAccept(1, 20, true), Is.True);
        using var baseline = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(baseline, replica.PlayerSession), Is.True);
        Assert.That(host.ItemStore.TryUpgrade(cargo, weapon.Id, [cargo.Entities[1]!.Id],
            [data.Modifiers.GetIndexById("ammo_capacity_flat")], data.SpaceStations.GetById("armory_station")), Is.True);
        using var updated = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(updated, replica.PlayerSession), Is.True);
        Assert.That(ItemSnapshotCodec.Apply(baseline, replica.PlayerSession), Is.True);
        var received = replica.InventoryController.InventorySnapshot;
        Assert.That(received.Slots[1], Is.Null);
        var upgraded = received.Slots[0]!;
        Assert.That(upgraded.Id, Is.EqualTo(weapon.Id));
        Assert.That(upgraded.WeaponRuntimeState!.Capacity, Is.EqualTo(85));
        Assert.That(upgraded.WeaponRuntimeState.Rounds, Is.EqualTo(79));
        Assert.That(upgraded.WeaponRuntimeState.NextEligibleTick, Is.EqualTo(weapon.WeaponRuntimeState.NextEligibleTick));
    }

    [Test]
    public void RestoredCargoRetainsIngredientQualityAndInstalledChoicesOnTheReplica()
    {
        using var host = new ShipItemTestContext();
        using var replica = new ShipItemTestContext();
        var (weapon, dust) = CreateItems();
        Assert.That(weapon.WeaponRuntimeState!.TryAccept(1, 20, true), Is.True);
        var container = host.InventoryController.ItemContainer;
        var slots = new ItemEntity?[container.Capacity];
        slots[0] = weapon;
        slots[1] = dust;
        var saved = new ItemContainerState(container.Id, 1, InventoryController.GrowthChunk, slots);
        host.ItemStore.Restore([new(container, saved)]);
        Assert.That(weapon.WeaponRuntimeState.TryAccept(4, 20, true), Is.True);

        using var payload = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(payload, replica.PlayerSession), Is.True);
        Assert.That(ItemSnapshotCodec.Apply(payload, replica.PlayerSession), Is.True);
        var cargo = replica.InventoryController.InventorySnapshot;
        var received = cargo.Slots[0]!;
        Assert.That(received, Is.EqualTo(weapon));
        Assert.That(received.BaseDefinition, Is.SameAs(weapon.BaseDefinition));
        Assert.That(((WeaponItemDefinition)received.ItemDefinition).Damage, Is.EqualTo(7.5));
        Assert.That(received.WeaponRuntimeState!.Capacity, Is.EqualTo(90));
        Assert.That(received.WeaponRuntimeState.Rounds, Is.EqualTo(89));
        Assert.That(cargo.Slots[1]!.Quality, Is.SameAs(dust.Quality));

        using var inventory = payload[7].AsGodotArray();
        using var ingredient = inventory[1].AsGodotArray();
        ingredient[10] = GameplayDefinitions.Current.StardustQualities.GetIndexById("impure");
        Assert.That(ItemSnapshotCodec.Apply(payload, replica.PlayerSession), Is.False);
        Assert.That(replica.InventoryController.InventorySnapshot, Is.SameAs(cargo));
    }

    [TestCase("missing-quality")]
    [TestCase("wrong-quality")]
    [TestCase("wrong-ingredient")]
    [TestCase("extra-ingredient")]
    [TestCase("missing-modifier")]
    [TestCase("unknown-modifier")]
    [TestCase("unavailable-modifier")]
    public void MalformedUpgradesRejectTheSnapshot(string malformed)
    {
        var data = GameplayDefinitions.Current;
        var (weapon, dust) = CreateItems();
        using var slots = ItemSnapshotCodec.EncodeSlots([weapon, dust]);
        using var equipment = slots[0].AsGodotArray();
        using var unused = slots[1].AsGodotArray();
        using var upgrades = equipment[11].AsGodotArray();
        using var shard = upgrades[0].AsGodotArray();
        Assert.That(equipment[1].AsInt32(), Is.EqualTo(data.Items.GetIndexById(weapon.DefinitionId)));
        Assert.That(shard[0].AsInt32(), Is.EqualTo(data.Items.GetIndexById("pale_cyan_shard")));
        Assert.That(shard[1].AsInt32(), Is.EqualTo(data.ShardQualities.GetIndexById("ordinary")));
        Assert.That(shard[2].AsInt32(), Is.EqualTo(data.Modifiers.GetIndexById("weapon_damage_flat")));
        switch (malformed)
        {
            case "missing-quality": unused[10] = -1; break;
            case "wrong-quality": shard[1] = long.MaxValue; break;
            case "wrong-ingredient": shard[0] = equipment[1]; break;
            case "extra-ingredient": upgrades.Add(shard); break;
            case "missing-modifier": shard.RemoveAt(2); break;
            case "unknown-modifier": shard[2] = int.MaxValue; break;
            case "unavailable-modifier": shard[2] = data.Modifiers.GetIndexById("weapon_damage_increased"); break;
        }
        Assert.That(ItemSnapshotCodec.DecodeSlots(slots, [], out _), Is.False);
    }

    private static (ItemEntity Weapon, ItemEntity Dust) CreateItems()
    {
        var data = GameplayDefinitions.Current;
        var damage = data.Modifiers.GetById("weapon_damage_flat");
        var upgrade = new AppliedIngredient((ShardItemDefinition)data.Items.GetById("pale_cyan_shard"),
            data.ShardQualities.GetById("ordinary"), [damage, damage, data.Modifiers.GetById("ammo_capacity_flat")]);
        Assert.That(ItemEntity.TryCreate(ItemEntityId.Create(), data.Items.GetById("vulcan_mk2"), 1,
            null, [upgrade], out var weapon), Is.True);
        var dust = new ItemEntity(ItemEntityId.Create(), data.Items.GetById("red_stardust"), 1,
            data.StardustQualities.GetById("radiant"));
        return (weapon!, dust);
    }
}
