using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class AbilitySetTests
{
    [Test]
    public void EquipmentSourcesFollowInstallationAndRemoval()
    {
        using var context = new ShipItemTestContext();
        var ship = context.PlayerSession.ControlledShip!;
        var abilities = ship.AbilitySet;
        var definition = GameplayDefinitions.Current.AbilityDefinitions.GetById("shieldRecharge");
        Assert.That(abilities.Contains("shieldRecharge"), Is.False);
        context.ItemStore.CreateItems(context.InventoryController.ItemContainer, "electromagnetic_deflector", 1);
        var item = context.InventoryController.InventorySnapshot.Slots[0]!;
        Assert.That(context.Transfer(new(0, ItemCellAddress.Inventory(0), item.Id,
            ItemCellAddress.Equipment("shield_generator"), null, context.InventoryController.Revision,
            context.EquipmentController.Revision)), Is.EqualTo(TransferResult.Success));
        Assert.That(abilities.TryGetSource("shieldRecharge", out var source), Is.True);
        Assert.That(source, Is.EqualTo(AbilitySource.Equipment("shield_generator", (long)item.Id.Value)));
        Assert.That(abilities.IsAvailable(definition, source), Is.True);
        Assert.That(context.Transfer(new(0, ItemCellAddress.Equipment("shield_generator"), item.Id,
            ItemCellAddress.Inventory(0), null, context.InventoryController.Revision,
            context.EquipmentController.Revision)), Is.EqualTo(TransferResult.Success));
        Assert.That(abilities.Contains("shieldRecharge"), Is.False);
        Assert.That(abilities.IsAvailable(definition, source), Is.False);
        context.ItemStore.CreateItems(context.InventoryController.ItemContainer, "plasma_field_deflector", 1);
        var replacement = context.InventoryController.InventorySnapshot.Slots[1]!;
        Assert.That(context.Transfer(new(0, ItemCellAddress.Inventory(1), replacement.Id,
            ItemCellAddress.Equipment("shield_generator"), null, context.InventoryController.Revision,
            context.EquipmentController.Revision)), Is.EqualTo(TransferResult.Success));
        Assert.That(abilities.Contains("shieldRecharge"), Is.True);
        Assert.That(abilities.IsAvailable(definition, source), Is.False);
        Assert.That(abilities.TryGetSource("shieldRecharge", out var current), Is.True);
        Assert.That(current.Entity, Is.EqualTo((long)replacement.Id.Value));
        Assert.That(abilities.IsAvailable(definition, current), Is.True);
    }

    [Test]
    public void NoSourceIsImplicitAndCargoDoesNotGrantSkills()
    {
        using var context = new ShipItemTestContext();
        var abilities = context.PlayerSession.ControlledShip!.AbilitySet;
        context.ItemStore.CreateItems(context.InventoryController.ItemContainer, "salvage_drones", 1);
        Assert.That(abilities.TryGetSource("salvageDrones", out _), Is.False);
        Assert.That(abilities.TryGetSource("unknown-ability", out _), Is.False);
    }
}
