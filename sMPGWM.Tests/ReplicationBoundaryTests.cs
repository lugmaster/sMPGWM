using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class ReplicationBoundaryTests
{

    [Test]
    public void ResourceAndEligibilitySnapshotsConverge()
    {
        var data = GameplayTestData.Load();
        var host = ShipRuntimeFixture.WithShield(100, 40);
        var client = ShipRuntimeFixture.WithShield(100, 40);
        var entity = Guid.NewGuid().ToString("N");
        host.SetShieldCurrent(17);
        host.SetFaction(2);
        host.SetCondition(data.Conditions.GetById("dead"), true);
        var rows = new Godot.Collections.Array { GameplaySnapshotCodec.Encode(entity, host.CaptureForSync()) };
        Assert.That(GameplaySnapshotCodec.TryDecode(rows, data, out var entries), Is.True);
        var entry = entries[0];
        Assert.That(client.Confirm(entry.Revision, entry.Current, entry.Behaviours, entry.FactionId, entry.Conditions, entry.Stats, entry.EnergyCurrent, entry.EnergyDepleted, entry.ShieldProtectionAvailable, entry.ShieldDowntimeDeadline, entry.AuthoritativeTick, entry.ConfigurationRevision, entry.AfterburnerActive, 0, entry.InstalledShipConfiguration), Is.True);
        Assert.That(client.Shield.Current, Is.EqualTo(17));
        Assert.That(client.IsAlive, Is.False);
        Assert.That(client.FactionId, Is.EqualTo(2));
        host.SetCondition(data.Conditions.GetById("dead"), false);
        var latest = new Godot.Collections.Array { GameplaySnapshotCodec.Encode(entity, host.CaptureForSync()) };
        Assert.That(GameplaySnapshotCodec.TryDecode(latest, data, out var updated), Is.True);
        var next = updated[0];
        Assert.That(client.Confirm(next.Revision, next.Current, next.Behaviours, next.FactionId, next.Conditions, next.Stats, next.EnergyCurrent, next.EnergyDepleted, next.ShieldProtectionAvailable, next.ShieldDowntimeDeadline, next.AuthoritativeTick, next.ConfigurationRevision, next.AfterburnerActive, 0, next.InstalledShipConfiguration), Is.True);
        Assert.That(client.IsAlive, Is.True);
        Assert.That(client.Confirm(entry.Revision, entry.Current, entry.Behaviours, entry.FactionId, entry.Conditions, entry.Stats, entry.EnergyCurrent, entry.EnergyDepleted, entry.ShieldProtectionAvailable, entry.ShieldDowntimeDeadline, entry.AuthoritativeTick, entry.ConfigurationRevision, entry.AfterburnerActive, 0, entry.InstalledShipConfiguration), Is.False);
        var dead = data.Conditions.GetIndexById("dead");
        using var encoded = rows[0].AsGodotArray();
        using var encodedConditions = encoded[5].AsGodotArray();
        Assert.That(encodedConditions[0].VariantType, Is.EqualTo(Godot.Variant.Type.Int));
        Assert.That(encodedConditions[0].AsInt32(), Is.EqualTo(dead));
        foreach (var mode in new[] { "unknown", "negative", "name", "duplicate", "faction", "tooMany" })
        {
            var malformed = rows.Duplicate(true);
            var row = malformed[0].AsGodotArray();
            var conditions = row[5].AsGodotArray();
            if (mode == "unknown") conditions[0] = data.Conditions.All.Count;
            else if (mode == "negative") conditions[0] = -1;
            else if (mode == "name") conditions[0] = "dead";
            else if (mode == "duplicate") conditions.Add(dead);
            else if (mode == "faction") row[4] = -1L;
            else for (var i = 0; i < ShipRuntime.MaxConditions; i++) conditions.Add(dead);
            Assert.That(GameplaySnapshotCodec.TryDecode(malformed, data, out var rejected), Is.False, mode);
            Assert.That(rejected, Is.Empty);
        }
    }

    [Test]
    public void InventoryCapacityFailureIsAtomic()
    {
        using var host = new ShipItemTestContext();
        using var client = new ShipItemTestContext();
        var store = host.ItemStore;
        Assert.Throws<ArgumentOutOfRangeException>(() => store.CreateContainer(ItemContainer.MaxCapacity + 1));
        Assert.That(store.CreateItems(host.InventoryController.ItemContainer, "ion_thruster", ItemContainer.MaxCapacity), Is.EqualTo(InventoryResult.Success));
        var snapshot = host.InventoryController.InventorySnapshot;
        var revision = host.InventoryController.Revision;
        Assert.That(snapshot.Capacity, Is.EqualTo(ItemSnapshotCodec.MaxInventorySlots));
        Assert.That(store.CreateItems(host.InventoryController.ItemContainer, "ion_thruster", 1), Is.EqualTo(InventoryResult.CapacityExceeded));
        Assert.That(host.InventoryController.Revision, Is.EqualTo(revision));
        Assert.That(host.InventoryController.InventorySnapshot, Is.SameAs(snapshot));
        Assert.That(ItemSnapshotCodec.Apply(ItemSnapshotCodec.Encode(host.PlayerSession), client.PlayerSession), Is.True);
        Assert.That(client.InventoryController.Capacity, Is.EqualTo(ItemContainer.MaxCapacity));
        Assert.That(client.InventoryController.InventorySnapshot.Slots[ItemContainer.MaxCapacity - 1]!.Id, Is.EqualTo(snapshot.Slots[ItemContainer.MaxCapacity - 1]!.Id));
    }

    [Test]
    public void EquipmentSourcesRequireCurrentIdentity()
    {
        using var items = new ShipItemTestContext();
        var ability = GameplayTestData.Load().AbilityDefinitions.GetById("shieldRecharge");
        var state = ShipRuntimeFixture.WithShield(100, 40);
        items.ItemStore.CreateItems(items.InventoryController.ItemContainer, "electromagnetic_deflector", 2);
        var first = items.InventoryController.InventorySnapshot.Slots[0]!;
        var second = items.InventoryController.InventorySnapshot.Slots[1]!;
        Assert.That(items.Transfer(new(0, ItemCellAddress.Inventory(0), first.Id, ItemCellAddress.Equipment("shield_generator"), null,
            items.InventoryController.Revision, items.EquipmentController.Revision)), Is.EqualTo(TransferResult.Success));
        var source = AbilitySource.Equipment("shield_generator", (long)first.Id.Value);
        Assert.That(source.TryResolve(ability.Id, items.EquipmentController, null, out _, out _), Is.True);
        Assert.That(items.Transfer(new(0, ItemCellAddress.Inventory(1), second.Id, ItemCellAddress.Equipment("shield_generator"), first.Id,
            items.InventoryController.Revision, items.EquipmentController.Revision)), Is.EqualTo(TransferResult.Success));
        Assert.That(source.TryResolve(ability.Id, items.EquipmentController, null, out _, out _), Is.False);
        Assert.That(AbilitySource.Equipment("shield_generator", (long)second.Id.Value).TryResolve(ability.Id, items.EquipmentController, null, out _, out _), Is.True);
    }
}
