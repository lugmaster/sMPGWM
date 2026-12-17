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
    [TestCase("forged identity", AbilityActivationResult.AbilitySourceChanged)]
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
        var equipment = ship.EquipmentController;
        ItemFixture.Place(world.ItemStore, equipment.ItemContainer, equipment.FindSlot("tool_fixture"), "basic_tool_fixture");
        Assert.That(equipment.SetConsumable("repair_drone", true, equipment.Revision), Is.EqualTo(TransferResult.Success));
        var cargo = ship.InventoryController;
        Assert.That(cargo.ItemStore.CreateItems(cargo.ItemContainer, "repair_drone", 1), Is.EqualTo(InventoryResult.Success));
        var stack = cargo.InventorySnapshot.Slots[0]!;
        var source = AbilitySource.Consumable(stack.DefinitionId, change == "forged identity" ? long.MaxValue : (long)stack.Id.Value);
        target.ShipRuntime.InitializeResources();
        target.ShipRuntime.SetHealthCurrent(10);
        ship.ShipRuntime.SetFaction(1);
        target.ShipRuntime.SetFaction(1);
        var processor = new AbilityCommandProcessor();
        ship.AbilitySelection.Replace([new("raiseHealth", source.Kind, source.Key)]);
        processor.Enqueue((1, 42, record.EntityId, owner.ControlGeneration, targetRecord.EntityId, "raiseHealth", source));
        switch (change)
        {
            case "deselected":
                ship.AbilitySelection.Replace([]);
                break;
            case "unequipped":
                Assert.That(equipment.SetConsumable("repair_drone", false, equipment.Revision), Is.EqualTo(TransferResult.Success));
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
        Assert.That(cargo.InventorySnapshot.Slots[0] == null, Is.EqualTo(expected == AbilityActivationResult.Accepted));
    }
}

