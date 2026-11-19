using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class AbilitySelectionTests
{
    [Test]
    public void SelectionIsDistinctImmutableAndHasNoHotbarCapacityLimit()
    {
        using var context = new ShipItemTestContext();
        var ship = context.Player.ControlledShip!;
        var entries = new AbilitySelectionEntry[13];
        for (var i = 0; i < 12; i++) entries[i] = new("shieldCapacityBoost", AbilitySourceKind.Grant, "grant:" + i);
        entries[12] = entries[0];
        ship.AbilitySelection.Replace(entries);
        var snapshot = ship.AbilitySelection.Entries;
        Assert.That(snapshot.Count, Is.EqualTo(12));
        entries[0] = new("revive", AbilitySourceKind.AllShips, "");
        Assert.That(snapshot[0].AbilityId, Is.EqualTo("shieldCapacityBoost"));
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
        var selection = context.Player.ControlledShip!.AbilitySelection;
        selection.Replace([new("revive", AbilitySourceKind.AllShips, "")]);
        var entries = selection.Entries;
        var revision = selection.Revision;
        Assert.Throws<ArgumentException>(() => selection.Replace([
            new("shieldCapacityBoost", AbilitySourceKind.Grant, "support"),
            new("unknown", AbilitySourceKind.Grant, "support")
        ]));
        Assert.Throws<ArgumentException>(() => selection.Replace([new("shieldCapacityBoost", AbilitySourceKind.Equipment, "missing-slot")]));
        Assert.Throws<ArgumentException>(() => selection.Replace([new("shieldCapacityBoost", AbilitySourceKind.AllShips, "")]));
        Assert.That(selection.Entries, Is.SameAs(entries));
        Assert.That(selection.Revision, Is.EqualTo(revision));
    }

    [Test]
    public void EquipmentSelectionSurvivesRemovalAndResolvesTheReplacementInstance()
    {
        using var context = new ShipItemTestContext();
        var ship = context.Player.ControlledShip!;
        var entry = new AbilitySelectionEntry("shieldCapacityBoost", AbilitySourceKind.Equipment, "shield_generator");
        ship.AbilitySelection.Replace([entry]);
        Assert.That(ship.AbilitySelection.TryGetSource(entry, out _), Is.False);
        context.Store.CreateItems(context.Inventory.Container, "electromagnetic_deflector", 1);
        var item = context.Inventory.Snapshot.Slots[0]!;
        Assert.That(context.Transfer(new(0, ItemCellAddress.Inventory(0), item.Id,
            ItemCellAddress.Equipment(entry.Key), null, context.Inventory.Revision, context.Equipment.Revision)), Is.EqualTo(TransferResult.Success));
        Assert.That(ship.AbilitySelection.TryGetSource(entry, out var original), Is.True);
        Assert.That(original.Entity, Is.EqualTo((long)item.Id.Value));
        Assert.That(context.Transfer(new(0, ItemCellAddress.Equipment(entry.Key), item.Id,
            ItemCellAddress.Inventory(0), null, context.Inventory.Revision, context.Equipment.Revision)), Is.EqualTo(TransferResult.Success));
        Assert.That(ship.AbilitySelection.Entries, Is.EqualTo(new[] { entry }));
        Assert.That(ship.AbilitySelection.TryGetSource(entry, out _), Is.False);
        context.Store.CreateItems(context.Inventory.Container, "plasma_field_deflector", 1);
        var replacement = context.Inventory.Snapshot.Slots[1]!;
        Assert.That(context.Transfer(new(0, ItemCellAddress.Inventory(1), replacement.Id,
            ItemCellAddress.Equipment(entry.Key), null, context.Inventory.Revision, context.Equipment.Revision)), Is.EqualTo(TransferResult.Success));
        Assert.That(ship.AbilitySelection.TryGetSource(entry, out var current), Is.True);
        Assert.That(current.Entity, Is.EqualTo((long)replacement.Id.Value));
        using var runtime = new AbilityRuntime(GameplayDefinitions.Current);
        Assert.That(ship.RequestAbility(runtime, entry.AbilityId, original, ship, 1), Is.EqualTo(AbilityActivationResult.AbilitySourceChanged));
        Assert.That(ship.RequestAbility(runtime, entry.AbilityId, current, ship, 1), Is.EqualTo(AbilityActivationResult.Accepted));
    }

    [Test]
    public void CapabilityDoesNotAuthorizeAnUnselectedAbilityOrAnotherGrant()
    {
        using var context = new ShipItemTestContext();
        var ship = context.Player.ControlledShip!;
        ship.Runtime.Grants.SetSource("first", ["shieldCapacityBoost"]);
        ship.Runtime.Grants.SetSource("second", ["shieldCapacityBoost"]);
        using var runtime = new AbilityRuntime(GameplayDefinitions.Current);
        Assert.That(ship.Abilities.Contains("shieldCapacityBoost"), Is.True);
        Assert.That(ship.AbilitySelection.Entries, Is.Empty);
        Assert.That(ship.RequestAbility(runtime, "shieldCapacityBoost", AbilitySource.Grant("first"), ship, 1),
            Is.EqualTo(AbilityActivationResult.AbilityNotSelected));
        ship.AbilitySelection.Replace([new("shieldCapacityBoost", AbilitySourceKind.Grant, "second")]);
        Assert.That(ship.AbilitySelection.TryGetSource("shieldCapacityBoost", out var source), Is.True);
        Assert.That(source, Is.EqualTo(AbilitySource.Grant("second")));
        Assert.That(ship.RequestAbility(runtime, "shieldCapacityBoost", AbilitySource.Grant("first"), ship, 1),
            Is.EqualTo(AbilityActivationResult.AbilityNotSelected));
        Assert.That(ship.RequestAbility(runtime, "shieldCapacityBoost", source, ship, 1), Is.EqualTo(AbilityActivationResult.Accepted));
    }

    [Test]
    public void SelectionAndCapabilitiesSurviveDeathRestorationAndRespawn()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        var restored = new GameWorld { AuthoritativeItems = true };
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        root.AddChild(world);
        root.AddChild(restored);
        using var runtime = new AbilityRuntime(GameplayDefinitions.Current);
        try
        {
            world.ApproveSpawn(1, new("fighter"));
            var owner = world.Players[1];
            var ship = owner.ControlledShip!;
            ship.AbilitySelection.Replace([new("shieldCapacityBoost", AbilitySourceKind.Equipment, "shield_generator")]);
            var entries = ship.AbilitySelection.Entries;
            Assert.That(ship.AbilitySelection.TryGetSource("shieldCapacityBoost", out var source), Is.True);
            ship.Runtime.SetHealthCurrent(0);
            Assert.That(ship.Abilities.Contains("shieldCapacityBoost"), Is.True);
            Assert.That(ship.RequestAbility(runtime, "shieldCapacityBoost", source, ship, 1), Is.EqualTo(AbilityActivationResult.CasterIsDead));
            restored.RestoreState(world.CaptureState(1, 0));
            var nextOwner = restored.Players[1];
            var next = nextOwner.ControlledShip!;
            Assert.That(next.AbilitySelection.Entries, Is.EqualTo(entries));
            Assert.That(next.Runtime.IsAlive, Is.False);
            Assert.That(restored.RequestRespawn(1, next.EntityId, nextOwner.ControlGeneration), Is.True);
            restored.StepPlayerRespawns(2, _ => true);
            Assert.That(next.AbilitySelection.Entries, Is.EqualTo(entries));
            Assert.That(next.AbilitySelection.TryGetSource("shieldCapacityBoost", out source), Is.True);
            Assert.That(next.RequestAbility(runtime, "shieldCapacityBoost", source, next, 3), Is.EqualTo(AbilityActivationResult.Accepted));
        }
        finally
        {
            restored.Free();
            world.Free();
        }
    }
}
