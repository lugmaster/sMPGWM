using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class DroneLaunchTests
{
    [Test]
    public void QueuedSelfCastPublishesOneLaunchOnlyAfterHostAcceptance()
    {
        const string item = "battery_drones", ability = "energyProductionSurge";
        using var context = new TestSessionContext();
        var network = context.GameSession.NetworkManager;
        var world = context.GameWorld;
        world.EnrollPlayer(1, "test:drone");
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = world.LocalParticipant!.ControlledShip!;
        var sync = network.SynchronizationCoordinator!;
        sync.Activate();
        var equipment = ship.EquipmentController;
        Assert.That(world.ItemStore.CreateItems(ship.InventoryController.ItemContainer, item, 2), Is.EqualTo(InventoryResult.Success));
        Assert.That(equipment.SetConsumable(item, true, equipment.Revision), Is.EqualTo(TransferResult.Success));
        ship.AbilitySelection.Replace([new(ability, AbilitySourceKind.Consumable, item)]);
        Assert.That(ship.AbilitySelection.TryGetSource(ability, out var source), Is.True);

        var launches = new List<AcceptedDroneLaunch>();
        network.DroneLaunchReceived += launches.Add;
        var tick = sync.CompletedTick + 1;
        var fixture = ship.GlobalTransform * ship.ShipRuntime.ToolFixturePoint;
        network.ActivateAbility(ability, ship.EntityId, source);
        Assert.That(launches, Is.Empty);
        network.GameplaySimulation.Step(tick, network.MovementReady, network.CompleteAbility);
        Assert.That(launches, Has.Count.EqualTo(1));
        var entity = network.GetNetworkEntityIndex(ship.EntityId);
        var index = network.AbilityRuntime.GameplayCatalogues.Items.GetIndexById(item);
        Assert.That(launches[0], Is.EqualTo(new AcceptedDroneLaunch(sync.Session, tick, launches[0].Sequence,
            entity, entity, index, fixture)));
        var effects = context.SceneWorld.GetNode<DronePresentationController>("DroneEffects");
        effects.Advance(tick + 30, 0, ship.ShipRuntime);
        Assert.That(effects.Metrics.Active, Is.EqualTo(1));
        network.ClearShotPresentation(sync.Session, tick + 30);
        Assert.That(effects.Metrics.Active, Is.Zero);
    }
}
