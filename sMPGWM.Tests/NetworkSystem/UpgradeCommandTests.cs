using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class UpgradeCommandTests
{
    [Test]
    public void HostQueuesAnImmutableSelectionAndPublishesOneInventoryRevision()
    {
        using var fixture = new CraftingCommandTests.Fixture("armory_station", "laser_mk1_recipe");
        var network = fixture.Network;
        var ship = fixture.Context.GameWorld.Players[1].ControlledShip!;
        var equipment = Add(fixture, "laser_mk2");
        var shard = Add(fixture, "pale_cyan_shard", "jagged");
        var damage = GameplayDefinitions.Current.Modifiers.GetIndexById("weapon_damage_flat");
        var ids = new[] { shard };
        var choices = new[] { damage, damage };
        var revision = ship.InventorySyncRevision;
        var feedback = new List<string>();
        network.UpgradeFinished += feedback.Add;
        Assert.That(network.RequestUpgrade(fixture.Station.Id, equipment, ids, choices), Is.True);
        Assert.That(network.UpgradePending, Is.True);
        Assert.That(network.RequestUpgrade(fixture.Station.Id, equipment, ids, choices), Is.False);
        Assert.That(ship.InventorySyncRevision, Is.EqualTo(revision));
        ids[0] = default;
        choices[0] = -1;
        fixture.Step();
        Assert.That(network.UpgradePending, Is.False);
        Assert.That(feedback, Is.EqualTo(new[] { "" }));
        Assert.That(ship.InventorySyncRevision, Is.EqualTo(revision + 1));
        var upgraded = fixture.Context.GameWorld.ItemStore.GetItem(equipment);
        Assert.That(upgraded.Upgrades, Has.Count.EqualTo(1));
        Assert.That(upgraded.Upgrades[0].Modifiers, Has.Count.EqualTo(2));
        Assert.That(ship.InventoryController.ItemContainer.Slots, Does.Not.Contain(shard));
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [TestCase("cargo")]
    [TestCase("undocked")]
    [TestCase("unavailable")]
    [TestCase("invalid_modifier")]
    public void HostRevalidatesAccessCargoAndSelectionAtCommit(string reason)
    {
        using var fixture = reason == "unavailable"
            ? new CraftingCommandTests.Fixture()
            : new CraftingCommandTests.Fixture("armory_station", "laser_mk1_recipe");
        var network = fixture.Network;
        var ship = fixture.Context.GameWorld.Players[1].ControlledShip!;
        var equipment = Add(fixture, "laser_mk2");
        var shard = Add(fixture, "pale_cyan_shard", "fractured");
        var choice = GameplayDefinitions.Current.Modifiers.GetIndexById(
            reason == "invalid_modifier" ? "health_flat" : "weapon_damage_flat");
        string? feedback = null;
        network.UpgradeFinished += message => feedback = message;
        Assert.That(network.RequestUpgrade(fixture.Station.Id, equipment, [shard], [choice]), Is.True);
        if (reason == "cargo") Add(fixture, "laser_mk1");
        if (reason == "undocked") Assert.That(network.RequestStationLiftoff(), Is.True);
        var revision = ship.InventorySyncRevision;
        fixture.Step();
        Assert.That(feedback, Is.Not.Null.And.Not.Empty);
        Assert.That(network.UpgradePending, Is.False);
        Assert.That(ship.InventorySyncRevision, Is.EqualTo(revision));
        Assert.That(fixture.Context.GameWorld.ItemStore.GetItem(equipment).Upgrades, Is.Empty);
        Assert.That(ship.InventoryController.ItemContainer.Slots, Does.Contain(shard));
    }

    private static ItemEntityId Add(CraftingCommandTests.Fixture fixture, string definition, string? quality = null)
    {
        var world = fixture.Context.GameWorld;
        var cargo = world.Players[1].ControlledShip!.InventoryController.ItemContainer;
        var before = cargo.Slots;
        Assert.That(world.ItemStore.CreateItems(cargo, definition, 1, quality), Is.EqualTo(InventoryResult.Success));
        for (var index = 0; index < cargo.Capacity; index++)
            if ((index >= before.Count || !before[index].HasValue) && cargo.Slots[index] is { } id) return id;
        throw new AssertionException("Created item missing from cargo.");
    }
}
