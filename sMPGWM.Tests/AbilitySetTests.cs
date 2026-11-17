using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GamePlaySystem;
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
        var ship = context.Player.ControlledShip!;
        var abilities = ship.Abilities;
        var definition = GameplayDefinitions.Current.Abilities.GetById("shieldCapacityBoost");
        Assert.That(abilities.Contains("shieldCapacityBoost"), Is.False);
        context.Store.CreateItems(context.Inventory.Container, "mock_standard_shield_generator", 1);
        var item = context.Inventory.Snapshot.Slots[0]!;
        Assert.That(context.Transfer(new(0, ItemCellAddress.Inventory(0), item.Id,
            ItemCellAddress.Equipment("shield_generator"), null, context.Inventory.Revision,
            context.Equipment.Revision)), Is.EqualTo(TransferResult.Success));
        Assert.That(abilities.TryGetSource("shieldCapacityBoost", out var source), Is.True);
        Assert.That(source, Is.EqualTo(AbilitySource.Equipment("shield_generator", (long)item.Id.Value)));
        Assert.That(abilities.IsAvailable(definition, source), Is.True);
        Assert.That(context.Transfer(new(0, ItemCellAddress.Equipment("shield_generator"), item.Id,
            ItemCellAddress.Inventory(0), null, context.Inventory.Revision,
            context.Equipment.Revision)), Is.EqualTo(TransferResult.Success));
        Assert.That(abilities.Contains("shieldCapacityBoost"), Is.False);
        Assert.That(abilities.IsAvailable(definition, source), Is.False);
        context.Store.CreateItems(context.Inventory.Container, "mock_advanced_shield_generator", 1);
        var replacement = context.Inventory.Snapshot.Slots[1]!;
        Assert.That(context.Transfer(new(0, ItemCellAddress.Inventory(1), replacement.Id,
            ItemCellAddress.Equipment("shield_generator"), null, context.Inventory.Revision,
            context.Equipment.Revision)), Is.EqualTo(TransferResult.Success));
        Assert.That(abilities.Contains("shieldCapacityBoost"), Is.True);
        Assert.That(abilities.IsAvailable(definition, source), Is.False);
        Assert.That(abilities.TryGetSource("shieldCapacityBoost", out var current), Is.True);
        Assert.That(current.Entity, Is.EqualTo((long)replacement.Id.Value));
        Assert.That(abilities.IsAvailable(definition, current), Is.True);
    }

    [Test]
    public void NamedGrantsRemainShipOwnedAcrossControlTransfer()
    {
        using var context = new ShipItemTestContext();
        var ship = context.Player.ControlledShip!;
        var abilities = ship.Abilities;
        ship.Runtime.Grants.SetSource("support", new[] { "shieldCapacityBoost" });
        using var runtime = new AbilityRuntime(GameplayDefinitions.Current);
        Assert.That(runtime.Activate("shieldCapacityBoost", new(ship.Runtime, ship.Runtime, 0), 1),
            Is.EqualTo(AbilityActivationResult.Accepted));
        var behaviour = ship.Runtime.ActiveBehaviours[0];
        using var agent = new HostileShipAgent(Godot.Vector2.Zero);
        agent.AssignShip(ship);
        Assert.That(context.Player.ControlledShip, Is.Null);
        Assert.That(ship.Abilities, Is.SameAs(abilities));
        Assert.That(abilities.TryGetSource("shieldCapacityBoost", out var source), Is.True);
        Assert.That(source, Is.EqualTo(AbilitySource.Grant("support")));
        Assert.That(ship.Runtime.ActiveBehaviours[0], Is.EqualTo(behaviour));
        context.Player.AssignShip(ship);
        Assert.That(agent.ControlledShip, Is.Null);
        Assert.That(ship.Abilities, Is.SameAs(abilities));
        Assert.That(abilities.Contains("shieldCapacityBoost"), Is.True);
        Assert.That(ship.Runtime.ActiveBehaviours[0], Is.EqualTo(behaviour));
        ship.Runtime.Grants.RemoveSource("support");
        Assert.That(abilities.Contains("shieldCapacityBoost"), Is.False);
        Assert.That(ship.Runtime.ActiveBehaviours[0], Is.EqualTo(behaviour));
    }

    [Test]
    public void GlobalSourcesAreDiscoveredAndUnknownAbilitiesAreAbsent()
    {
        using var context = new ShipItemTestContext();
        var abilities = context.Player.ControlledShip!.Abilities;
        Assert.That(abilities.TryGetSource("revive", out var source), Is.True);
        Assert.That(source, Is.EqualTo(AbilitySource.AllShips));
        Assert.That(abilities.IsAvailable(GameplayDefinitions.Current.Abilities.GetById("revive"), source), Is.True);
        Assert.That(abilities.TryGetSource("unknown-ability", out _), Is.False);
    }
}
