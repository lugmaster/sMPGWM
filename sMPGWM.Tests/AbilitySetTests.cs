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
        var definition = GameplayDefinitions.Current.AbilityDefinitions.GetById("shieldCapacityBoost");
        Assert.That(abilities.Contains("shieldCapacityBoost"), Is.False);
        context.ItemStore.CreateItems(context.InventoryController.ItemContainer, "electromagnetic_deflector", 1);
        var item = context.InventoryController.InventorySnapshot.Slots[0]!;
        Assert.That(context.Transfer(new(0, ItemCellAddress.Inventory(0), item.Id,
            ItemCellAddress.Equipment("shield_generator"), null, context.InventoryController.Revision,
            context.EquipmentController.Revision)), Is.EqualTo(TransferResult.Success));
        Assert.That(abilities.TryGetSource("shieldCapacityBoost", out var source), Is.True);
        Assert.That(source, Is.EqualTo(AbilitySource.Equipment("shield_generator", (long)item.Id.Value)));
        Assert.That(abilities.IsAvailable(definition, source), Is.True);
        Assert.That(context.Transfer(new(0, ItemCellAddress.Equipment("shield_generator"), item.Id,
            ItemCellAddress.Inventory(0), null, context.InventoryController.Revision,
            context.EquipmentController.Revision)), Is.EqualTo(TransferResult.Success));
        Assert.That(abilities.Contains("shieldCapacityBoost"), Is.False);
        Assert.That(abilities.IsAvailable(definition, source), Is.False);
        context.ItemStore.CreateItems(context.InventoryController.ItemContainer, "plasma_field_deflector", 1);
        var replacement = context.InventoryController.InventorySnapshot.Slots[1]!;
        Assert.That(context.Transfer(new(0, ItemCellAddress.Inventory(1), replacement.Id,
            ItemCellAddress.Equipment("shield_generator"), null, context.InventoryController.Revision,
            context.EquipmentController.Revision)), Is.EqualTo(TransferResult.Success));
        Assert.That(abilities.Contains("shieldCapacityBoost"), Is.True);
        Assert.That(abilities.IsAvailable(definition, source), Is.False);
        Assert.That(abilities.TryGetSource("shieldCapacityBoost", out var current), Is.True);
        Assert.That(current.Entity, Is.EqualTo((long)replacement.Id.Value));
        Assert.That(abilities.IsAvailable(definition, current), Is.True);
    }

    [Test]
    public void RemovingNamedGrantDoesNotRemoveAnAlreadyAppliedBehaviour()
    {
        using var context = new ShipItemTestContext();
        var ship = context.PlayerSession.ControlledShip!;
        var abilities = ship.AbilitySet;
        ship.ShipRuntime.AbilityGrants.SetSource("support", new[] { "shieldCapacityBoost" });
        using var runtime = new AbilityRuntime(GameplayDefinitions.Current);
        Assert.That(runtime.Activate("shieldCapacityBoost", new(ship.ShipRuntime, ship.ShipRuntime, 0), 1),
            Is.EqualTo(AbilityActivationResult.Accepted));
        var behaviour = ship.ShipRuntime.ActiveBehaviours[0];
        Assert.That(abilities.TryGetSource("shieldCapacityBoost", out var source), Is.True);
        Assert.That(source, Is.EqualTo(AbilitySource.Grant("support")));
        Assert.That(ship.ShipRuntime.ActiveBehaviours[0], Is.EqualTo(behaviour));
        ship.ShipRuntime.AbilityGrants.RemoveSource("support");
        Assert.That(abilities.Contains("shieldCapacityBoost"), Is.False);
        Assert.That(ship.ShipRuntime.ActiveBehaviours[0], Is.EqualTo(behaviour));
    }

    [Test]
    public void GlobalSourcesAreDiscoveredAndUnknownAbilitiesAreAbsent()
    {
        using var context = new ShipItemTestContext();
        var abilities = context.PlayerSession.ControlledShip!.AbilitySet;
        Assert.That(abilities.TryGetSource("revive", out var source), Is.True);
        Assert.That(source, Is.EqualTo(AbilitySource.AllShips));
        Assert.That(abilities.IsAvailable(GameplayDefinitions.Current.AbilityDefinitions.GetById("revive"), source), Is.True);
        Assert.That(abilities.TryGetSource("unknown-ability", out _), Is.False);
    }
}
