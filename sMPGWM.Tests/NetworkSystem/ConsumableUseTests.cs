using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class ConsumableUseTests
{
    [TestCase("battery_drones", "energyProductionSurge", false)]
    [TestCase("mining_kit", "miningEfficiencyBoost", true)]
    public void QueuedSelfCastPublishesOneUseOnlyAfterHostAcceptance(string item, string ability, bool kit)
    {
        using var context = new TestSessionContext();
        var network = context.GameSession.NetworkManager;
        var world = context.GameWorld;
        world.EnrollPlayer(1, "test:consumable");
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = world.LocalParticipant!.ControlledShip!;
        var sync = network.SynchronizationCoordinator!;
        sync.Activate();
        var equipment = ship.EquipmentController;
        Assert.That(world.ItemStore.CreateItems(ship.InventoryController.ItemContainer, item, 2), Is.EqualTo(InventoryResult.Success));
        Assert.That(equipment.SetConsumable(item, true, equipment.Revision), Is.EqualTo(TransferResult.Success));
        ship.AbilitySelection.Replace([new(ability, AbilitySourceKind.Consumable, item)]);
        Assert.That(ship.AbilitySelection.TryGetSource(ability, out var source), Is.True);

        var uses = new List<AcceptedConsumableUse>();
        network.ConsumableUseReceived += uses.Add;
        var tick = sync.CompletedTick + 1;
        var fixture = ship.GlobalTransform * ship.ShipRuntime.ToolFixturePoint;
        network.ActivateAbility(ability, ship.EntityId, source);
        Assert.That(uses, Is.Empty);
        network.GameplaySimulation.Step(tick, network.MovementReady, network.CompleteAbility);
        Assert.That(uses, Has.Count.EqualTo(1));
        var entity = network.GetNetworkEntityIndex(ship.EntityId);
        var index = network.AbilityRuntime.GameplayCatalogues.Items.GetIndexById(item);
        Assert.That(uses[0], Is.EqualTo(new AcceptedConsumableUse(sync.Session, tick, uses[0].Sequence,
            entity, entity, index, fixture)));
        var effects = context.SceneWorld.GetNode<ConsumablePresentationController>("ConsumableEffects");
        effects.Advance(tick + 30, 0, ship.ShipRuntime);
        Assert.That(effects.DroneMetrics.Active, Is.EqualTo(kit ? 0 : 1));
        Assert.That(effects.KitMetrics.Active, Is.EqualTo(kit ? 1 : 0));
        network.ClearShotPresentation(sync.Session, tick + 30);
        Assert.That(effects.HasActiveEffects, Is.False);
    }
}
