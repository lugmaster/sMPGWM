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
    [Test]
    public void SuccessfulUseConsumesOneAndCooldownRejectionPreservesStack()
    {
        using var context = new ShipItemTestContext();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var ship = context.Player.ControlledShip!;
        ship.Runtime.InitializeResources();
        ship.Runtime.SetHealthCurrent(10);
        context.Store.CreateItems(context.Inventory.Container, "heal-mock-item", 3);
        var item = context.Inventory.Snapshot.Slots[0]!;
        var source = AbilitySource.Consumable(item.DefinitionId, checked((long)item.Id.Value));
        ship.AbilitySelection.Replace([new("heal", source.Kind, source.Key)]);
        Assert.That(ship.RequestAbility(abilities, "heal", source, ship, 100), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.Runtime.Health.Current, Is.EqualTo(45));
        Assert.That(context.Inventory.Snapshot.Slots[0]!.Count, Is.EqualTo(2));
        Assert.That(ship.RequestAbility(abilities, "heal", source, ship, 101), Is.EqualTo(AbilityActivationResult.OnCooldown));
        Assert.That(context.Inventory.Snapshot.Slots[0]!.Count, Is.EqualTo(2));
        Assert.That(ship.RequestAbility(abilities, "heal", source, ship, 280), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(context.Inventory.Snapshot.Slots[0]!.Count, Is.EqualTo(1));
    }

    [Test]
    public void ConsumableMustBelongToCasterAndBeSelected()
    {
        using var context = new ShipItemTestContext();
        using var foreign = new ShipItemTestContext();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var ship = context.Player.ControlledShip!;
        foreign.Store.CreateItems(foreign.Inventory.Container, "heal-mock-item", 2);
        var item = foreign.Inventory.Snapshot.Slots[0]!;
        var source = AbilitySource.Consumable(item.DefinitionId, checked((long)item.Id.Value));
        Assert.That(ship.RequestAbility(abilities, "heal", source, ship, 1), Is.EqualTo(AbilityActivationResult.AbilityNotSelected));
        ship.AbilitySelection.Replace([new("heal", source.Kind, source.Key)]);
        Assert.That(ship.RequestAbility(abilities, "heal", source, ship, 1), Is.EqualTo(AbilityActivationResult.AbilitySourceChanged));
        Assert.That(foreign.Inventory.Snapshot.Slots[0]!.Count, Is.EqualTo(2));
    }

    [Test]
    public void LastItemIsConsumedBeforeGameplayObserversRun()
    {
        using var context = new ShipItemTestContext();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var ship = context.Player.ControlledShip!;
        ship.Runtime.InitializeResources();
        ship.Runtime.SetHealthCurrent(10);
        context.Store.CreateItems(context.Inventory.Container, "heal-mock-item", 1);
        var item = context.Inventory.Snapshot.Slots[0]!;
        var source = AbilitySource.Consumable(item.DefinitionId, checked((long)item.Id.Value));
        ship.AbilitySelection.Replace([new("heal", source.Kind, source.Key)]);
        var observed = false;
        ship.Runtime.Changed += () =>
        {
            observed = true;
            Assert.That(context.Inventory.Snapshot.Slots[0], Is.Null);
            Assert.That(ship.RequestAbility(abilities, "heal", source, ship, 100), Is.EqualTo(AbilityActivationResult.AbilitySourceChanged));
        };
        Assert.That(ship.RequestAbility(abilities, "heal", source, ship, 100), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(observed, Is.True);
    }

    [Test]
    public void HotbarBlocksCooldownWithoutLosingItsAssignment()
    {
        using var context = new ShipItemTestContext();
        using var transfers = new InventoryEquipmentTransferService(context.Inventory, context.Equipment);
        var ready = true;
        using var hotbar = new ItemHotbarController(context.Inventory, context.Equipment, transfers)
        {
            SupportsAbility = id => GameplayDefinitions.Current.Abilities.IsSupported(id, out _),
            AbilityAvailable = _ => ready
        };
        context.Store.CreateItems(context.Inventory.Container, "heal-mock-item", 2);
        var session = transfers.OpenEditSession();
        hotbar.SetEditSession(session);
        Assert.That(hotbar.Assign(new(session, hotbar.Revision, 0, ItemCellAddress.Inventory(0),
            context.Inventory.Snapshot.Slots[0]!.Id, context.Inventory.Revision, context.Equipment.Revision)), Is.EqualTo(HotbarResult.Success));
        Assert.That(hotbar.CaptureAbilitySelection(), Is.EqualTo(new[] { new AbilitySelectionEntry("heal", AbilitySourceKind.Consumable, "heal-mock-item") }));
        ready = false;
        Assert.That(hotbar.Resolve(0).Available, Is.False);
        Assert.That(hotbar.Activate(0, _ => Assert.Fail(), _ => Assert.Fail()), Is.EqualTo(HotbarResult.Unavailable));
        ready = true;
        Assert.That(hotbar.Resolve(0).Available, Is.True);
        Assert.That(hotbar.Entries[0], Is.EqualTo(new ConsumableHotbarBinding("heal-mock-item")));
    }

    [Test]
    public void DevelopmentLoadoutSeedsAllFiveConsumables()
    {
        using var context = new ShipItemTestContext();
        new DevelopmentLoadout().Equip(context.Player.ControlledShip!, context.Inventory);
        foreach (var id in new[] { "heal", "disrupted", "revive", "onDeathFailSafe", "energyProductionSurge" })
        {
            var found = false;
            foreach (var item in context.Inventory.Snapshot.Slots)
            {
                if (item?.DefinitionId != id + "-mock-item") continue;
                Assert.That(item.Count, Is.EqualTo(20));
                Assert.That(item.Definition.CategoryId, Is.EqualTo("consumable"));
                Assert.That(item.Definition.AbilityIds, Is.EqualTo(new[] { id }));
                found = true;
            }
            Assert.That(found, Is.True, id);
        }
    }
}
