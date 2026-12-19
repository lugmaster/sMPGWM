using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.ItemSystem;

[Category("Godot")]
public sealed class RuntimeHotbarTests
{
    [Test]
    public void RuntimeSelectionSurvivesTransferAndCannotFollowAReplacementSkill()
    {
        using var host = new ShipItemTestContext();
        using var client = new ShipItemTestContext();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var ship = host.PlayerSession.ControlledShip!;
        ship.ConfigureEquipment(host.ItemStore, true);
        var inventory = host.InventoryController;
        var equipment = host.EquipmentController;
        var key = "hightech_slot_1";
        var address = ItemCellAddress.Equipment(key);
        var slot = equipment.FindSlot(key);
        ItemFixture.Place(host.ItemStore, equipment.ItemContainer, equipment.FindSlot("reactor"), "neutron_reactor");
        ItemFixture.Place(host.ItemStore, equipment.ItemContainer, equipment.FindSlot("battery"), "lithium_graphite_battery");
        var module = ItemFixture.Place(host.ItemStore, equipment.ItemContainer, slot, "psionic_amplifier");
        var skill = ItemFixture.Place(host.ItemStore, inventory.ItemContainer, 0, "psionic_runtime_remove_disrupted");
        ItemFixture.Place(host.ItemStore, inventory.ItemContainer, 1, "psionic_runtime_infection");
        ItemFixture.Place(host.ItemStore, inventory.ItemContainer, 2, "psionic_runtime_remove_infection");
        ItemFixture.Place(host.ItemStore, inventory.ItemContainer, 3, "psionic_runtime_delayed_explosion");
        Assert.That(ship.AbilitySet.Contains("removeDisrupted"), Is.False);
        TransferResult Install(int index, int position, long tick) => host.PlayerSession.Transfer(
            new(0, ItemCellAddress.Inventory(index), inventory.InventorySnapshot.Slots[index]!.Id, address, module.Id,
                inventory.Revision, equipment.Revision, RuntimeSlot: position), tick);
        TransferResult Remove(int index, int position, long tick) => host.PlayerSession.Transfer(
            new(0, address, module.Id, ItemCellAddress.Inventory(index), null, inventory.Revision, equipment.Revision,
                RuntimeSlot: position), tick);
        for (var i = 0; i < 3; i++) Assert.That(Install(i, i, 0), Is.EqualTo(TransferResult.Success));

        using var transfers = new InventoryEquipmentTransferService(inventory, equipment);
        using var hotbar = new ItemHotbarController(inventory, equipment, transfers);
        var session = transfers.OpenEditSession();
        hotbar.SetEditSession(session);
        var assignment = new HotbarAssignmentRequest(session, hotbar.Revision, 0, address, module.Id,
            inventory.Revision, equipment.Revision);
        Assert.That(hotbar.Assign(assignment), Is.EqualTo(HotbarResult.IneligibleSource));
        Assert.That(hotbar.Assign(assignment with { AbilityId = "removeDisrupted" }), Is.EqualTo(HotbarResult.Success));
        ship.AbilitySelection.Replace(hotbar.CaptureAbilitySelection());
        Assert.That(ship.AbilitySelection.TryGetSource("removeDisrupted", out var source), Is.True);
        Assert.That(source.Entity, Is.EqualTo(skill.Id.Value));
        ship.ShipRuntime.InitializeResources();
        for (var tick = 1; tick <= 15; tick++) ship.ShipRuntime.AdvanceResources(tick);
        Assert.That(ship.RequestAbility(abilities, "removeDisrupted", source, ship, 16), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(Remove(0, 0, 195), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(Install(3, 0, 195), Is.EqualTo(TransferResult.IncompatiblePlacement));
        var pending = assignment with { HotbarRevision = hotbar.Revision, AbilityId = "infection" };
        Assert.That(Install(3, 1, 195), Is.EqualTo(TransferResult.Success));
        Assert.That(hotbar.Assign(pending), Is.EqualTo(HotbarResult.StaleRevision));

        using var snapshot = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(snapshot, client.PlayerSession), Is.True);
        var replica = client.EquipmentController.EquipmentSnapshot.Slots[slot]!;
        Assert.That(replica.RuntimeSlots[0]!.Id, Is.EqualTo(skill.Id));
        Assert.That(replica.RuntimeSlots[0]!.CooldownDeadlineTicks[0], Is.EqualTo(196));
        Assert.That(replica.RuntimeSlots[1]!.DefinitionId, Is.EqualTo("psionic_runtime_delayed_explosion"));

        Assert.That(host.PlayerSession.Transfer(new(0, address, module.Id, ItemCellAddress.Inventory(4), null,
            inventory.Revision, equipment.Revision), 195), Is.EqualTo(TransferResult.Success));
        Assert.That(ship.ShipRuntime.AbilityCooldowns, Is.Empty);
        Assert.That(host.PlayerSession.Transfer(new(0, ItemCellAddress.Inventory(4), module.Id, address, null,
            inventory.Revision, equipment.Revision), 195), Is.EqualTo(TransferResult.Success));
        Assert.That(ship.ShipRuntime.AbilityDeadline("removeDisrupted", source), Is.EqualTo(196));
        Assert.That(Remove(0, 0, 195), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(Remove(0, 0, 196), Is.EqualTo(TransferResult.Success));
        Assert.That(Install(3, 0, 196), Is.EqualTo(TransferResult.Success));
        Assert.That(hotbar.Resolve(0).Available, Is.False);
        Assert.That(ship.RequestAbility(abilities, "removeDisrupted", source, ship, 197), Is.EqualTo(AbilityActivationResult.AbilitySourceChanged));
        Assert.That(Install(0, 0, 197), Is.EqualTo(TransferResult.Success));
        Assert.That(hotbar.Resolve(0).Available, Is.True);
        Assert.That(hotbar.Entries[0], Is.EqualTo(new EquipmentAbilityHotbarBinding(key, "removeDisrupted")));
    }

    [Test]
    public void IdenticalGeneratorsKeepSeparateCooldownsAcrossSwaps()
    {
        using var host = new ShipItemTestContext();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var ship = host.PlayerSession.ControlledShip!;
        ship.ConfigureEquipment(host.ItemStore, true);
        var inventory = host.InventoryController;
        var equipment = host.EquipmentController;
        const string key = "shield_generator";
        ItemFixture.Place(host.ItemStore, equipment.ItemContainer, equipment.FindSlot("reactor"), "neutron_reactor");
        ItemFixture.Place(host.ItemStore, equipment.ItemContainer, equipment.FindSlot("battery"), "lithium_graphite_battery");
        var first = ItemFixture.Place(host.ItemStore, equipment.ItemContainer, equipment.FindSlot(key), "electromagnetic_deflector");
        var second = ItemFixture.Place(host.ItemStore, inventory.ItemContainer, 0, first.DefinitionId);
        ship.ShipRuntime.InitializeResources();
        for (var tick = 1; tick <= 60; tick++) ship.ShipRuntime.AdvanceResources(tick);
        var firstSource = AbilitySource.Equipment(key, (long)first.Id.Value);
        var secondSource = AbilitySource.Equipment(key, (long)second.Id.Value);
        ship.AbilitySelection.Replace([new("shieldRecharge", firstSource.Kind, key)]);
        ship.ShipRuntime.SetShieldCurrent(10);
        Assert.That(ship.RequestAbility(abilities, "shieldRecharge", firstSource, ship, 60), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(host.PlayerSession.Transfer(new(0, ItemCellAddress.Inventory(0), second.Id, ItemCellAddress.Equipment(key),
            first.Id, inventory.Revision, equipment.Revision), 61), Is.EqualTo(TransferResult.Success));
        Assert.That(ship.RequestAbility(abilities, "shieldRecharge", firstSource, ship, 61), Is.EqualTo(AbilityActivationResult.AbilitySourceChanged));
        Assert.That(ship.RequestAbility(abilities, "shieldRecharge", secondSource, ship, 61), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(host.PlayerSession.Transfer(new(0, ItemCellAddress.Inventory(0), first.Id, ItemCellAddress.Equipment(key),
            second.Id, inventory.Revision, equipment.Revision), 62), Is.EqualTo(TransferResult.Success));
        Assert.That(ship.ShipRuntime.AbilityDeadline("shieldRecharge", firstSource), Is.EqualTo(360));
        Assert.That(ship.RequestAbility(abilities, "shieldRecharge", firstSource, ship, 62), Is.EqualTo(AbilityActivationResult.OnCooldown));
        Assert.That(host.ItemStore.GetItem(second.Id).CooldownDeadlineTicks[0], Is.EqualTo(361));
    }

    [Test]
    public void StoredAmplifierRestoresAllIdentitiesAndIndependentTimers()
    {
        var items = GameplayDefinitions.Current.Items;
        var store = new ItemStore();
        var cargo = store.CreateContainer(1);
        var storage = store.CreateContainer(1);
        var module = new ItemEntity(ItemEntityId.Create(), items.GetById("psionic_amplifier"), 1);
        var runtime = new ItemEntity(ItemEntityId.Create(), items.GetById("psionic_runtime_infection"), 1);
        module.RuntimeSlots[2] = runtime;
        runtime.CooldownDeadlineTicks[0] = 220;
        Assert.That(store.Confirm([new(cargo, [module], 1)]), Is.True);
        Assert.That(store.TransferItem(module.Id, new(cargo.Id, 0), new(storage.Id, 0), 1, 0),
            Is.EqualTo(TransferResult.Success));
        var state = store.Capture(storage);
        runtime.CooldownDeadlineTicks[0] = 330;
        var restored = new ItemStore();
        var container = restored.CreateContainer(1);
        restored.Restore([new(container, state)]);
        var current = restored.GetItem(module.Id);
        Assert.That(current.RuntimeSlots[0], Is.Null);
        Assert.That(current.RuntimeSlots[2]!.Id, Is.EqualTo(runtime.Id));
        Assert.That(current.RuntimeSlots[2]!.CooldownDeadlineTicks[0], Is.EqualTo(220));
        var extra = restored.CreateContainer(1);
        var conflict = new ItemContainerState(new(runtime.Id.Value), 1, 0, [null]);
        Assert.Throws<ArgumentException>(() => restored.Restore([new(extra, conflict)]));
        Assert.That(extra.Revision, Is.Zero);
        current.RuntimeSlots[2]!.CooldownDeadlineTicks[0] = 440;
        Assert.That(state.Slots[0]!.RuntimeSlots[2]!.CooldownDeadlineTicks[0], Is.EqualTo(220));
    }

    [TestCase("electromagnetic_deflector", "shield_generator", "shieldRecharge")]
    [TestCase("plasma_field_deflector", "shield_generator", "shieldRecharge")]
    [TestCase("cloaking_device", "hightech_slot_2", "cloak")]
    [TestCase("shield_blocker", "hightech_slot_2", "shieldBlock")]
    [TestCase("short_range_teleporter", "hightech_slot_2", "shortRangeTeleport")]
    public void DevelopmentEquipmentHotbarResolvesPhysicalSource(string id, string slot, string skill)
    {
        using var host = new ShipItemTestContext();
        var ship = host.PlayerSession.ControlledShip!;
        var inventory = host.InventoryController;
        var equipment = host.EquipmentController;
        new DevelopmentLoadout().Equip(ship, inventory);
        using var transfers = new InventoryEquipmentTransferService(inventory, equipment);
        using var hotbar = new ItemHotbarController(inventory, equipment, transfers);
        var session = transfers.OpenEditSession();
        hotbar.SetEditSession(session);
        var index = 0;
        while (index < inventory.Capacity && inventory.InventorySnapshot.Slots[index]?.DefinitionId != id) index++;
        Assert.That(index, Is.LessThan(inventory.Capacity), id);
        var item = inventory.InventorySnapshot.Slots[index]!;
        var address = ItemCellAddress.Equipment(slot);
        var previous = equipment.EquipmentSnapshot.Slots[equipment.FindSlot(slot)];
        Assert.That(transfers.Transfer(new(session, ItemCellAddress.Inventory(index), item.Id, address,
            previous?.Id, inventory.Revision, equipment.Revision)), Is.EqualTo(TransferResult.Success));
        Assert.That(hotbar.Assign(new(session, hotbar.Revision, 0, address, item.Id, inventory.Revision,
            equipment.Revision)), Is.EqualTo(HotbarResult.Success));
        ship.AbilitySelection.Replace(hotbar.CaptureAbilitySelection());
        Assert.That(hotbar.Activate(0, _ => Assert.Fail(), request =>
        {
            Assert.That(request.Binding, Is.EqualTo(new EquipmentAbilityHotbarBinding(slot, skill)));
            Assert.That(hotbar.TrySource(request.Binding, out var entry, out var source), Is.True);
            Assert.That(entry, Is.EqualTo(item.GetAbility(0)));
            Assert.That(source.Entity, Is.EqualTo(item.Id.Value));
            Assert.That(ship.AbilitySelection.TryGetSource(skill, out var selected), Is.True);
            Assert.That(selected, Is.EqualTo(source));
        }), Is.EqualTo(HotbarResult.Success));
    }

    [Test]
    public void DevelopmentInventoryCanBindEveryRuntimeConsumableAndHazardousLauncher()
    {
        using var host = new ShipItemTestContext();
        var ship = host.PlayerSession.ControlledShip!;
        var inventory = host.InventoryController;
        var equipment = host.EquipmentController;
        new DevelopmentLoadout().Equip(ship, inventory);
        using var transfers = new InventoryEquipmentTransferService(inventory, equipment);
        using var hotbar = new ItemHotbarController(inventory, equipment, transfers);
        var session = transfers.OpenEditSession();
        hotbar.SetEditSession(session);
        var key = "hightech_slot_2";
        var address = ItemCellAddress.Equipment(key);
        var index = 0;
        while (index < inventory.Capacity && inventory.InventorySnapshot.Slots[index]?.DefinitionId != "psionic_amplifier") index++;
        Assert.That(index, Is.LessThan(inventory.Capacity), "psionic_amplifier");
        var module = inventory.InventorySnapshot.Slots[index]!;
        Assert.That(transfers.Transfer(new(session, ItemCellAddress.Inventory(index), module.Id, address, null,
            inventory.Revision, equipment.Revision)), Is.EqualTo(TransferResult.Success));

        var seen = new HashSet<string>();
        var position = 0;
        for (index = 0; index < inventory.Capacity; index++)
        {
            if (inventory.InventorySnapshot.Slots[index] is not { } item ||
                item.ItemDefinition is not (ConsumableItemDefinition or PsionicRuntimeItemDefinition) || !seen.Add(item.DefinitionId)) continue;
            var bag = ItemCellAddress.Inventory(index);
            var runtime = item.ItemDefinition is PsionicRuntimeItemDefinition;
            if (runtime)
                Assert.That(transfers.Transfer(new(session, bag, item.Id, address, module.Id, inventory.Revision,
                    equipment.Revision, RuntimeSlot: 0)), Is.EqualTo(TransferResult.Success));
            else Assert.That(equipment.SetConsumable(item.DefinitionId, true, equipment.Revision), Is.EqualTo(TransferResult.Success));
            Assert.That(hotbar.Assign(new(session, hotbar.Revision, position, runtime ? address : bag,
                runtime ? module.Id : item.Id, inventory.Revision, equipment.Revision)), Is.EqualTo(HotbarResult.Success));
            Assert.That(hotbar.Resolve(position).Available, Is.True, item.DefinitionId);
            Assert.That(hotbar.TrySource(hotbar.Entries[position], out var entry, out var source), Is.True);
            Assert.That(entry, Is.EqualTo(item.GetAbility(0)));
            Assert.That(source.Entity, Is.EqualTo(item.Id.Value));
            ship.AbilitySelection.Replace(hotbar.CaptureAbilitySelection());
            Assert.That(hotbar.Activate(position, _ => Assert.Fail(), request =>
            {
                Assert.That(request.Binding, Is.EqualTo(hotbar.Entries[position]));
                Assert.That(ship.AbilitySelection.TryGetSource(entry.AbilityId, out var selected), Is.True);
                Assert.That(selected, Is.EqualTo(source));
            }), Is.EqualTo(HotbarResult.Success));
            if (!runtime) Assert.That(equipment.SetConsumable(item.DefinitionId, false, equipment.Revision), Is.EqualTo(TransferResult.Success));
            position++;
        }
        Assert.That(seen, Is.EquivalentTo(new[]
        {
            "psionic_runtime_disruptive_explosion", "psionic_runtime_remove_disrupted", "psionic_runtime_infection",
            "psionic_runtime_remove_infection", "psionic_runtime_delayed_explosion", "psionic_runtime_psionic_drain",
            "salvage_drones", "repair_drone", "shield_stabilizing_drone", "disrupter_drone", "sabotage_drone",
            "battery_drones", "health_kit", "shield_kit", "energy_kit", "weapon_kit", "mining_kit"
        }));

        var weapon = ItemCellAddress.Equipment("weapon_2");
        var weaponSlot = equipment.FindSlot("weapon_2");
        for (var tier = 1; tier <= 5; tier++)
        {
            var id = $"hazardous_rocket_launcher_mk{tier}";
            index = 0;
            while (index < inventory.Capacity && inventory.InventorySnapshot.Slots[index]?.DefinitionId != id) index++;
            Assert.That(index, Is.LessThan(inventory.Capacity), id);
            var launcher = inventory.InventorySnapshot.Slots[index]!;
            var previous = equipment.EquipmentSnapshot.Slots[weaponSlot]!;
            Assert.That(transfers.Transfer(new(session, ItemCellAddress.Inventory(index), launcher.Id, weapon,
                previous.Id, inventory.Revision, equipment.Revision)), Is.EqualTo(TransferResult.Success));
            if (tier == 1)
                Assert.That(hotbar.Assign(new(session, hotbar.Revision, position, weapon, launcher.Id,
                    inventory.Revision, equipment.Revision)), Is.EqualTo(HotbarResult.Success));
            Assert.That(hotbar.Activate(position, _ => Assert.Fail(), request =>
            {
                Assert.That(request.Binding, Is.EqualTo(new WeaponHotbarBinding("weapon_2")));
                Assert.That(request.DefinitionId, Is.EqualTo(id));
            }), Is.EqualTo(HotbarResult.Success));
        }
    }
}
