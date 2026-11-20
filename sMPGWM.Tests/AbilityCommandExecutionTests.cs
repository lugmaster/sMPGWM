using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class AbilityCommandExecutionTests
{
    [TestCase("accepted", AbilityActivationResult.Accepted)]
    [TestCase("grant revoked", AbilityActivationResult.AbilitySourceChanged)]
    [TestCase("unequipped", AbilityActivationResult.AbilitySourceChanged)]
    [TestCase("generation changed", AbilityActivationResult.CasterChanged)]
    [TestCase("not ready", AbilityActivationResult.CasterChanged)]
    [TestCase("condition changed", AbilityActivationResult.CasterIsDead)]
    [TestCase("target removed", AbilityActivationResult.TargetIsNotALivingAlly)]
    [TestCase("deselected", AbilityActivationResult.AbilityNotSelected)]
    public void ExecutionRevalidatesQueuedCommands(string change, AbilityActivationResult expected)
    {
        using var context = new TestWorldContext(authoritative: false);
        var world = context.GameWorld;
        using var runtime = new AbilityRuntime(GameplayTestData.Load());
        var record = world.ApproveSpawn(1, new("fighter"));
        var owner = world.Players[1];
        var ship = owner.ControlledShip!;
        var targetRecord = world.ApproveSpawn(2, new("fighter"));
        var target = world.Entities[targetRecord.EntityId];
        ship.ShipRuntime.AbilityGrants.SetSource("skill:pilot", new[] { "shieldCapacityBoost" });
        var source = AbilitySource.Grant("skill:pilot");
        Assert.That(owner.ControlledShip!.InventoryController.ItemStore.CreateItems(owner.ControlledShip!.InventoryController.ItemContainer, "electromagnetic_deflector", 1),
            Is.EqualTo(InventoryResult.Success));
        var generator = owner.ControlledShip!.InventoryController.InventorySnapshot.Slots[0]!;
        if (change == "unequipped")
        {
            Assert.That(owner.Transfer(new(0, ItemCellAddress.Inventory(0), generator.Id,
                ItemCellAddress.Equipment("shield_generator"), null, owner.ControlledShip!.InventoryController.Revision, ship.EquipmentController.Revision)),
                Is.EqualTo(TransferResult.Success));
            source = AbilitySource.Equipment("shield_generator", (long)generator.Id.Value);
        }
        var processor = new AbilityCommandProcessor();
        ship.AbilitySelection.Replace([new("shieldCapacityBoost", source.Kind, source.Key)]);
        processor.Enqueue((1, 42, record.EntityId, owner.ControlGeneration, targetRecord.EntityId, "shieldCapacityBoost", source));
        switch (change)
        {
            case "deselected":
                ship.AbilitySelection.Replace([]);
                break;
            case "grant revoked":
                ship.ShipRuntime.AbilityGrants.RemoveSource("skill:pilot");
                ship.ShipRuntime.AbilityGrants.SetSource("another grant", new[] { "shieldCapacityBoost" });
                break;
            case "unequipped":
                Assert.That(owner.Transfer(new(0, ItemCellAddress.Equipment("shield_generator"), generator.Id,
                    ItemCellAddress.Inventory(0), null, owner.ControlledShip!.InventoryController.Revision, ship.EquipmentController.Revision)),
                    Is.EqualTo(TransferResult.Success));
                break;
            case "generation changed":
                owner.AssignShip(null);
                owner.AssignShip(ship);
                break;
            case "condition changed":
                ship.ShipRuntime.SetCondition(runtime.GameplayCatalogues.Conditions.GetById("dead"), true);
                break;
            case "target removed":
                world.DestroyEntity(targetRecord.EntityId);
                break;
        }
        var completions = new List<(int Peer, long Request, AbilityActivationResult Result)>();
        processor.Step(20, world, runtime,
            _ => change != "not ready", (peer, request, result) => completions.Add((peer, request, result)));
        Assert.That(completions, Is.EqualTo(new[] { (1, 42L, expected) }));
        Assert.That(processor.Count, Is.Zero);
        Assert.That(target.ShipRuntime.ActiveBehaviours.Count, Is.EqualTo(expected == AbilityActivationResult.Accepted ? 1 : 0));
    }
}

