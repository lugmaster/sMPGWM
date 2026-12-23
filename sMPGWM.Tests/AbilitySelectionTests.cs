using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class AbilitySelectionTests
{
    [Test]
    public void SelectionIsDistinctImmutableAndHasNoHotbarCapacityLimit()
    {
        using var context = new ShipItemTestContext();
        var ship = context.PlayerSession.ControlledShip!;
        var entries = new AbilitySelectionEntry[13];
        for (var i = 0; i < 12; i++) entries[i] = new(GameplayDefinitions.Current.AbilityDefinitions.All[i].Id, AbilitySourceKind.Equipment, "shield_generator");
        entries[12] = entries[0];
        ship.AbilitySelection.Replace(entries);
        var snapshot = ship.AbilitySelection.Entries;
        Assert.That(snapshot.Count, Is.EqualTo(12));
        entries[0] = new("salvageDrones", AbilitySourceKind.Consumable, "salvage_drones");
        Assert.That(snapshot[0].AbilityId, Is.EqualTo(GameplayDefinitions.Current.AbilityDefinitions.All[0].Id));
        var revision = ship.AbilitySelection.Revision;
        ship.AbilitySelection.Replace(snapshot);
        Assert.That(ship.AbilitySelection.Revision, Is.EqualTo(revision));
        ship.AbilitySelection.Replace([]);
        Assert.That(snapshot.Count, Is.EqualTo(12));
        Assert.That(ship.AbilitySelection.Entries, Is.Empty);
    }

    [Test]
    public void InvalidReplacementDoesNotPartiallyChangeSelection()
    {
        using var context = new ShipItemTestContext();
        var selection = context.PlayerSession.ControlledShip!.AbilitySelection;
        selection.Replace([new("salvageDrones", AbilitySourceKind.Consumable, "salvage_drones")]);
        var entries = selection.Entries;
        var revision = selection.Revision;
        Assert.Throws<ArgumentException>(() => selection.Replace([
            new("shieldRecharge", AbilitySourceKind.Equipment, "shield_generator"),
            new("unknown", AbilitySourceKind.Equipment, "shield_generator")
        ]));
        Assert.Throws<ArgumentException>(() => selection.Replace([new("shieldRecharge", AbilitySourceKind.Equipment, "missing-slot")]));
        Assert.Throws<ArgumentException>(() => selection.Replace([new("shieldRecharge", AbilitySourceKind.Consumable, "repair_drone")]));
        Assert.That(selection.Entries, Is.SameAs(entries));
        Assert.That(selection.Revision, Is.EqualTo(revision));
    }

    [Test]
    public void EquipmentSelectionSurvivesRemovalAndResolvesTheReplacementInstance()
    {
        using var context = new ShipItemTestContext();
        var ship = context.PlayerSession.ControlledShip!;
        var entry = new AbilitySelectionEntry("shieldRecharge", AbilitySourceKind.Equipment, "shield_generator");
        ship.AbilitySelection.Replace([entry]);
        Assert.That(ship.AbilitySelection.TryGetSource(entry, out _), Is.False);
        context.ItemStore.CreateItems(context.InventoryController.ItemContainer, "electromagnetic_deflector", 1);
        var item = context.InventoryController.InventorySnapshot.Slots[0]!;
        Assert.That(context.Transfer(new(0, ItemCellAddress.Inventory(0), item.Id,
            ItemCellAddress.Equipment(entry.Key), null, context.InventoryController.Revision, context.EquipmentController.Revision)), Is.EqualTo(TransferResult.Success));
        Assert.That(ship.AbilitySelection.TryGetSource(entry, out var original), Is.True);
        Assert.That(original.Entity, Is.EqualTo((long)item.Id.Value));
        Assert.That(context.Transfer(new(0, ItemCellAddress.Equipment(entry.Key), item.Id,
            ItemCellAddress.Inventory(0), null, context.InventoryController.Revision, context.EquipmentController.Revision)), Is.EqualTo(TransferResult.Success));
        Assert.That(ship.AbilitySelection.Entries, Is.EqualTo(new[] { entry }));
        Assert.That(ship.AbilitySelection.TryGetSource(entry, out _), Is.False);
        context.ItemStore.CreateItems(context.InventoryController.ItemContainer, "plasma_field_deflector", 1);
        var replacement = context.InventoryController.InventorySnapshot.Slots[1]!;
        Assert.That(context.Transfer(new(0, ItemCellAddress.Inventory(1), replacement.Id,
            ItemCellAddress.Equipment(entry.Key), null, context.InventoryController.Revision, context.EquipmentController.Revision)), Is.EqualTo(TransferResult.Success));
        Assert.That(ship.AbilitySelection.TryGetSource(entry, out var current), Is.True);
        Assert.That(current.Entity, Is.EqualTo((long)replacement.Id.Value));
        using var runtime = new AbilityRuntime(GameplayDefinitions.Current);
        Assert.That(ship.RequestAbility(runtime, entry.AbilityId, original, ship, 1), Is.EqualTo(AbilityActivationResult.AbilitySourceChanged));
        Assert.That(ship.RequestAbility(runtime, entry.AbilityId, current, ship, 1), Is.EqualTo(AbilityActivationResult.InsufficientEnergy));
    }

    [Test]
    public void ShortcutCannotAuthorizeMissingEquipment()
    {
        using var context = new ShipItemTestContext();
        var ship = context.PlayerSession.ControlledShip!;
        using var runtime = new AbilityRuntime(GameplayDefinitions.Current);
        var source = AbilitySource.Equipment("shield_generator", 1);
        Assert.That(ship.RequestAbility(runtime, "shieldRecharge", source, ship, 1),
            Is.EqualTo(AbilityActivationResult.AbilityNotSelected));
        ship.AbilitySelection.Replace([new("shieldRecharge", source.Kind, source.Key)]);
        Assert.That(ship.RequestAbility(runtime, "shieldRecharge", source, ship, 1),
            Is.EqualTo(AbilityActivationResult.AbilitySourceChanged));
    }

    [Test]
    public void HeldBlockEndsWhenGeneratorIsSwappedAndDoesNotResumeFromASave()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        using var restored = new TestWorldContext();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var world = context.GameWorld;
        world.ApproveSpawn(1, new("fighter_m"));
        var ship = world.Players[1].ControlledShip!;
        ship.AbilitySelection.Replace([new("shieldBlock", AbilitySourceKind.Equipment, "shield_generator")]);
        Assert.That(ship.AbilitySelection.TryGetSource("shieldBlock", out var source), Is.True);
        Assert.That(ship.RequestAbility(abilities, "shieldBlock", source, ship, 1), Is.EqualTo(AbilityActivationResult.Accepted));
        ship.ShipRuntime.AdvanceResources(1);
        var shield = ship.ShipPresentation.Shield;
        shield._Process(2);
        Assert.That(shield.Visible, Is.True);
        Assert.That(shield.IsProcessing(), Is.False);
        restored.GameWorld.RestoreState(world.CaptureState(1, abilities.CaptureSequence()));
        var saved = restored.GameWorld.Players[1].ControlledShip!.ShipRuntime;
        Assert.That(saved.IsBlocking, Is.False);
        Assert.That(saved.Energy, Is.EqualTo(ship.ShipRuntime.Energy));
        Assert.That(ship.ShipRuntime.IsBlocking, Is.True);

        var equipment = ship.EquipmentController;
        var inventory = ship.InventoryController;
        var index = inventory.InventorySnapshot.EmptyAddresses[0];
        var deflector = ItemFixture.Place(inventory.ItemStore, inventory.ItemContainer, index, "electromagnetic_deflector");
        var generator = equipment.EquipmentSnapshot.Slots[equipment.FindSlot(source.Key)]!;
        Assert.That(world.Players[1].Transfer(new(0, ItemCellAddress.Inventory(index), deflector.Id,
            ItemCellAddress.Equipment(source.Key), generator.Id, inventory.Revision, equipment.Revision)), Is.EqualTo(TransferResult.Success));
        Assert.That(ship.ShipRuntime.IsBlocking, Is.False);
        Assert.That(shield.Visible, Is.False);
        Assert.That(ship.AbilitySet.Contains("shieldRecharge"), Is.True);
    }

    [Test]
    public void SelectionAndCapabilitiesSurviveDeathRestorationAndRespawn()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        using var restoredContext = new TestWorldContext();
        var world = context.GameWorld;
        var restored = restoredContext.GameWorld;
        using var runtime = new AbilityRuntime(GameplayDefinitions.Current);
        world.ApproveSpawn(1, new("fighter"));
        var owner = world.Players[1];
        var ship = owner.ControlledShip!;
        ship.AbilitySelection.Replace([new("shieldBlock", AbilitySourceKind.Equipment, "shield_generator")]);
        var entries = ship.AbilitySelection.Entries;
        Assert.That(ship.AbilitySelection.TryGetSource("shieldBlock", out var source), Is.True);
        ship.ShipRuntime.SetHealthCurrent(0);
        Assert.That(ship.AbilitySet.Contains("shieldBlock"), Is.True);
        Assert.That(ship.RequestAbility(runtime, "shieldBlock", source, ship, 1), Is.EqualTo(AbilityActivationResult.CasterIsDead));
        restored.RestoreState(world.CaptureState(1, 0));
        var nextOwner = restored.Players[1];
        var next = nextOwner.ControlledShip!;
        Assert.That(next.AbilitySelection.Entries, Is.EqualTo(entries));
        Assert.That(next.ShipRuntime.IsAlive, Is.False);
        Assert.That(restored.RequestRespawn(1, next.EntityId, nextOwner.ControlGeneration), Is.True);
        restored.StepPlayerRespawns(2, _ => true);
        Assert.That(next.AbilitySelection.Entries, Is.EqualTo(entries));
        Assert.That(next.AbilitySelection.TryGetSource("shieldBlock", out source), Is.True);
        Assert.That(next.RequestAbility(runtime, "shieldBlock", source, next, 3), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(next.ShipRuntime.IsBlocking, Is.True);
    }
}
