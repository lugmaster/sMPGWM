using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.ShipSystem;

[Category("Godot")]
public sealed class ShipTransferServiceTests
{
    [Test]
    public void UnimplementedOperationLeavesBothShipsAndTheirContentsUntouched()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        try
        {
            world.ApproveSpawn(1, new("fighter"));
            var player = world.Players[1];
            var original = player.ControlledShip!;
            var next = world.AgentSpawner.Spawn(GameplayTestData.SupportFighterId, Vector2.Zero, 0, 2);
            var agent = next.Agent;
            var generation = player.ControlGeneration;
            var originalInventory = original.InventoryController.InventorySnapshot;
            var originalEquipment = original.EquipmentController.EquipmentSnapshot;
            var originalAbilities = original.AbilitySet;
            var nextAbilities = next.Definition.Enemy!.Abilities;
            Assert.That(originalAbilities.Contains("shieldCapacityBoost"), Is.True);
            Assert.That(nextAbilities[0].Ability, Is.EqualTo("shieldCapacityBoost"));

            var service = new ShipTransferService();
            Assert.Throws<NotImplementedException>(() => service.TransferShip(1, original, next));

            Assert.That(player.ControlledShip, Is.SameAs(original));
            Assert.That(player.ControlGeneration, Is.EqualTo(generation));
            Assert.That(original.ControllingPlayer, Is.SameAs(player));
            Assert.That(next.Agent, Is.SameAs(agent));
            Assert.That(agent!.ControlledShip, Is.SameAs(next));
            Assert.That(original.InventoryController.InventorySnapshot, Is.SameAs(originalInventory));
            Assert.That(original.EquipmentController.EquipmentSnapshot, Is.SameAs(originalEquipment));
            Assert.That(next.ShipRuntime.IsEnemy, Is.True);
            Assert.That(original.AbilitySet, Is.SameAs(originalAbilities));
            Assert.That(next.Definition.Enemy.Abilities, Is.SameAs(nextAbilities));
            Assert.That(originalAbilities.Contains("shieldCapacityBoost"), Is.True);
            Assert.That(nextAbilities[0].Ability, Is.EqualTo("shieldCapacityBoost"));
        }
        finally { world.Free(); }
    }
}
