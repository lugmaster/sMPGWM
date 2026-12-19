using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.LoadoutSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class ConsumableAbilityTests
{
    private static void EquipHeal(ShipItemTestContext context)
    {
        var equipment = context.EquipmentController;
        Support.ItemFixture.Place(context.ItemStore, equipment.ItemContainer, equipment.FindSlot("tool_fixture"), "basic_tool_fixture");
        Assert.That(equipment.SetConsumable("repair_drone", true, equipment.Revision), Is.EqualTo(TransferResult.Success));
    }

    [Test]
    public void SuccessfulUseConsumesOneAndCooldownRejectionPreservesStack()
    {
        using var context = new ShipItemTestContext();
        EquipHeal(context);
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var ship = context.PlayerSession.ControlledShip!;
        ship.ShipRuntime.InitializeResources();
        ship.ShipRuntime.SetHealthCurrent(10);
        context.ItemStore.CreateItems(context.InventoryController.ItemContainer, "repair_drone", 3);
        var item = context.InventoryController.InventorySnapshot.Slots[0]!;
        var source = AbilitySource.Consumable(item.DefinitionId, checked((long)item.Id.Value));
        ship.AbilitySelection.Replace([new("raiseHealth", source.Kind, source.Key)]);
        Assert.That(ship.RequestAbility(abilities, "raiseHealth", source, ship, 100), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.ShipRuntime.Health.Current, Is.EqualTo(45));
        Assert.That(context.InventoryController.InventorySnapshot.Slots[0]!.Count, Is.EqualTo(2));
        Assert.That(ship.RequestAbility(abilities, "raiseHealth", source, ship, 101), Is.EqualTo(AbilityActivationResult.OnCooldown));
        Assert.That(context.InventoryController.InventorySnapshot.Slots[0]!.Count, Is.EqualTo(2));
        Assert.That(ship.RequestAbility(abilities, "raiseHealth", source, ship, 280), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(context.InventoryController.InventorySnapshot.Slots[0]!.Count, Is.EqualTo(1));
    }

    [Test]
    public void SeparateDroneStacksShareOneTimerEvenWhenTheFirstStackIsGone()
    {
        using var context = new ShipItemTestContext();
        EquipHeal(context);
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var ship = context.PlayerSession.ControlledShip!;
        ship.ShipRuntime.InitializeResources();
        ship.ShipRuntime.SetHealthCurrent(10);
        var inventory = context.InventoryController.ItemContainer;
        var first = Support.ItemFixture.Place(context.ItemStore, inventory, 0, "repair_drone");
        var second = Support.ItemFixture.Place(context.ItemStore, inventory, 1, "repair_drone", 2);
        var source = AbilitySource.Consumable(first.DefinitionId, (long)first.Id.Value);
        var other = AbilitySource.Consumable(second.DefinitionId, (long)second.Id.Value);
        ship.AbilitySelection.Replace([new("raiseHealth", source.Kind, source.Key)]);
        Assert.That(ship.RequestAbility(abilities, "raiseHealth", source, ship, 1), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(inventory.Slots[0], Is.Null);
        Assert.That(ship.RequestAbility(abilities, "raiseHealth", other, ship, 180), Is.EqualTo(AbilityActivationResult.OnCooldown));
        Assert.That(context.ItemStore.GetItem(second.Id).Count, Is.EqualTo(2));
        Assert.That(ship.RequestAbility(abilities, "raiseHealth", other, ship, 181), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(context.ItemStore.GetItem(second.Id).Count, Is.EqualTo(1));
    }

    [Test]
    public void ConsumableMustBelongToCasterAndBeSelected()
    {
        using var context = new ShipItemTestContext();
        EquipHeal(context);
        using var foreign = new ShipItemTestContext();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var ship = context.PlayerSession.ControlledShip!;
        foreign.ItemStore.CreateItems(foreign.InventoryController.ItemContainer, "repair_drone", 2);
        var item = foreign.InventoryController.InventorySnapshot.Slots[0]!;
        var source = AbilitySource.Consumable(item.DefinitionId, checked((long)item.Id.Value));
        Assert.That(ship.RequestAbility(abilities, "raiseHealth", source, ship, 1), Is.EqualTo(AbilityActivationResult.AbilityNotSelected));
        ship.AbilitySelection.Replace([new("raiseHealth", source.Kind, source.Key)]);
        Assert.That(ship.RequestAbility(abilities, "raiseHealth", source, ship, 1), Is.EqualTo(AbilityActivationResult.AbilitySourceChanged));
        Assert.That(foreign.InventoryController.InventorySnapshot.Slots[0]!.Count, Is.EqualTo(2));
    }

    [Test]
    public void LastItemIsConsumedBeforeGameplayObserversRun()
    {
        using var context = new ShipItemTestContext();
        EquipHeal(context);
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var ship = context.PlayerSession.ControlledShip!;
        ship.ShipRuntime.InitializeResources();
        ship.ShipRuntime.SetHealthCurrent(10);
        context.ItemStore.CreateItems(context.InventoryController.ItemContainer, "repair_drone", 1);
        var item = context.InventoryController.InventorySnapshot.Slots[0]!;
        var source = AbilitySource.Consumable(item.DefinitionId, checked((long)item.Id.Value));
        ship.AbilitySelection.Replace([new("raiseHealth", source.Kind, source.Key)]);
        var observed = false;
        ship.ShipRuntime.Changed += () =>
        {
            observed = true;
            Assert.That(context.InventoryController.InventorySnapshot.Slots[0], Is.Null);
            Assert.That(ship.RequestAbility(abilities, "raiseHealth", source, ship, 100), Is.EqualTo(AbilityActivationResult.AbilitySourceChanged));
        };
        Assert.That(ship.RequestAbility(abilities, "raiseHealth", source, ship, 100), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(observed, Is.True);
    }

    [Test]
    public void HotbarBlocksCooldownWithoutLosingItsAssignment()
    {
        using var context = new ShipItemTestContext();
        EquipHeal(context);
        using var transfers = new InventoryEquipmentTransferService(context.InventoryController, context.EquipmentController);
        var ready = true;
        var checks = 0;
        using var hotbar = new ItemHotbarController(context.InventoryController, context.EquipmentController, transfers)
        {
            SupportsAbility = id => GameplayDefinitions.Current.AbilityDefinitions.IsSupported(id, out _),
            AbilityAvailable = (_, _) => { checks++; return ready; }
        };
        context.ItemStore.CreateItems(context.InventoryController.ItemContainer, "repair_drone", 2);
        var session = transfers.OpenEditSession();
        hotbar.SetEditSession(session);
        Assert.That(hotbar.Assign(new(session, hotbar.Revision, 0, ItemCellAddress.Inventory(0),
            context.InventoryController.InventorySnapshot.Slots[0]!.Id, context.InventoryController.Revision, context.EquipmentController.Revision)), Is.EqualTo(HotbarResult.Success));
        Assert.That(hotbar.CaptureAbilitySelection(), Is.EqualTo(new[] { new AbilitySelectionEntry("raiseHealth", AbilitySourceKind.Consumable, "repair_drone") }));
        checks = 0;
        for (var i = 0; i < hotbar.Entries.Count; i++) hotbar.Resolve(i);
        Assert.That(checks, Is.EqualTo(1), "Each hotbar cell should only check its own ability.");
        ready = false;
        Assert.That(hotbar.Resolve(0).Available, Is.False);
        Assert.That(hotbar.Activate(0, _ => Assert.Fail(), _ => Assert.Fail()), Is.EqualTo(HotbarResult.Unavailable));
        ready = true;
        Assert.That(hotbar.Resolve(0).Available, Is.True);
        Assert.That(hotbar.Entries[0], Is.EqualTo(new ConsumableHotbarBinding("repair_drone")));
    }

    [Test]
    public void DevelopmentLoadoutSeedsAllConsumables()
    {
        using var context = new ShipItemTestContext();
        new DevelopmentLoadout().Equip(context.PlayerSession.ControlledShip!, context.InventoryController);
        foreach (var id in new[] { "salvage_drones", "repair_drone", "shield_stabilizing_drone", "disrupter_drone",
                     "sabotage_drone", "battery_drones", "health_kit", "shield_kit", "energy_kit", "weapon_kit", "mining_kit" })
        {
            var quantity = 0;
            foreach (var item in context.InventoryController.InventorySnapshot.Slots)
            {
                if (item?.DefinitionId != id) continue;
                Assert.That(ItemHotbarPolicy.IsConsumable(item.ItemDefinition), Is.True);
                Assert.That(item.ItemDefinition.Abilities, Has.Length.EqualTo(1));
                quantity += item.Count;
            }
            Assert.That(quantity, Is.EqualTo(20), id);
        }
    }
}
