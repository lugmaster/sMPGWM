using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class AgentAbilityControllerTests
{
    [Test]
    public void EquipmentSupportInterruptsFireForSelfThenCompanionAndDoesNotRefreshActiveBuffs()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        world.ApproveSpawn(1, new("fighter"));
        world.Players[1].ControlledShip!.GlobalPosition = new(400, 0);
        var ship = Spawn(world, Vector2.Zero);
        var companion = Spawn(world, new(0, 200));
        ship.Agent!.Step(world, abilities, 1);
        Assert.That(ship.ShipRuntime.Shield.Capacity, Is.EqualTo(150));
        Assert.That(companion.ShipRuntime.ActiveBehaviours, Is.Empty);
        Assert.That(ship.ShipInputState.FireMask, Is.Zero);
        ship.Agent.Step(world, abilities, 2);
        Assert.That(companion.ShipRuntime.Shield.Capacity, Is.EqualTo(150));
        Assert.That(ship.ShipInputState.FireMask, Is.Zero);
        var selfBuff = ship.ShipRuntime.ActiveBehaviours[0];
        var companionBuff = companion.ShipRuntime.ActiveBehaviours[0];
        ship.Agent.Step(world, abilities, 3);
        companion.Agent!.Step(world, abilities, 3);
        Assert.That(ship.ShipInputState.FireMask, Is.EqualTo(1));
        Assert.That(ship.ShipRuntime.ActiveBehaviours[0], Is.EqualTo(selfBuff));
        Assert.That(companion.ShipRuntime.ActiveBehaviours[0], Is.EqualTo(companionBuff));
        Assert.That(abilities.CaptureSequence(), Is.EqualTo(2));
    }

    [TestCase("out of range")]
    [TestCase("dead")]
    [TestCase("hostile")]
    [TestCase("other squad")]
    [TestCase("no squad")]
    public void CompanionMustBeLivingInRangeAndInTheSameSquad(string rejection)
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        var ship = Spawn(world, Vector2.Zero, rejection == "no squad" ? 0 : 7);
        var companion = Spawn(world, new(0, 200), rejection == "other squad" ? 8 : 7);
        if (rejection == "out of range") companion.GlobalPosition = new(601, 0);
        if (rejection == "dead") companion.ShipRuntime.SetCondition(abilities.GameplayCatalogues.Conditions.GetById("dead"), true);
        if (rejection == "hostile") companion.ShipRuntime.SetFaction(3);
        ship.Agent!.Step(world, abilities, 1);
        ship.Agent.Step(world, abilities, 2);
        Assert.That(ship.ShipRuntime.ActiveBehaviours, Has.Count.EqualTo(1));
        Assert.That(companion.ShipRuntime.ActiveBehaviours, Is.Empty);
        Assert.That(abilities.CaptureSequence(), Is.EqualTo(1));
    }

    [TestCase("replica")]
    [TestCase("silenced")]
    [TestCase("dead")]
    [TestCase("unequipped")]
    [TestCase("unselected")]
    public void IneligibleAgentDoesNotActivate(string rejection)
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        var ship = Spawn(world, Vector2.Zero);
        if (rejection == "unselected") ship.AbilitySelection.Replace(Array.Empty<AbilitySelectionEntry>());
        if (rejection == "replica") world.AuthoritativeItems = false;
        if (rejection is "silenced" or "dead")
            ship.ShipRuntime.SetCondition(abilities.GameplayCatalogues.Conditions.GetById(rejection), true);
        if (rejection == "unequipped")
        {
            var equipment = ship.EquipmentController;
            var index = equipment.FindSlot("shield_generator");
            var generator = equipment.EquipmentSnapshot.Slots[index]!;
            Assert.That(world.ItemStore.TransferItem(generator.Id, new(equipment.ItemContainer.Id, index),
                new(ship.InventoryController.ItemContainer.Id, 0), equipment.Revision, ship.InventoryController.Revision), Is.EqualTo(TransferResult.Success));
        }
        ship.Agent!.Step(world, abilities, 1);
        Assert.That(ship.ShipRuntime.ActiveBehaviours, Is.Empty);
        Assert.That(abilities.CaptureSequence(), Is.Zero);
    }

    [Test]
    public void SimulationExecutesAgentAbilitiesAndReappliesOnlyAfterExpiration()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var simulation = new GameplaySimulation(world, abilities);
        var ship = Spawn(world, Vector2.Zero);
        simulation.Step(1, _ => true, (_, _, _) => { });
        var original = ship.ShipRuntime.ActiveBehaviours[0];
        simulation.Step(2, _ => true, (_, _, _) => { });
        Assert.That(ship.ShipRuntime.ActiveBehaviours[0], Is.EqualTo(original));
        simulation.Step(original.Deadline, _ => true, (_, _, _) => { });
        Assert.That(ship.ShipRuntime.ActiveBehaviours, Has.Count.EqualTo(1));
        Assert.That(ship.ShipRuntime.ActiveBehaviours[0].RuntimeId, Is.Not.EqualTo(original.RuntimeId));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SimulationRunsSupportOnlyOnHostAndBothAgentsObserveAcceptedBuffs(bool authoritative)
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var simulation = new GameplaySimulation(world, abilities);
        var first = Spawn(world, Vector2.Zero);
        var second = Spawn(world, new(0, 200));
        world.AuthoritativeItems = authoritative;
        simulation.Step(1, _ => true, (_, _, _) => { });
        simulation.Step(2, _ => true, (_, _, _) => { });
        Assert.That(first.ShipRuntime.ActiveBehaviours, Has.Count.EqualTo(authoritative ? 1 : 0));
        Assert.That(second.ShipRuntime.ActiveBehaviours, Has.Count.EqualTo(authoritative ? 1 : 0));
        Assert.That(abilities.CaptureSequence(), Is.EqualTo(authoritative ? 2 : 0));
    }

    [Test]
    public void ControllerRejectsAnotherShipsAbilitySet()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        var first = Spawn(world, Vector2.Zero);
        var second = Spawn(world, new(0, 200));
        Assert.Throws<ArgumentException>(() => new AgentAbilityController(first, second.AbilitySet, [new("shieldCapacityBoost")]));
    }

    [Test]
    public void LoadoutSelectionCanBeRemovedAndReselectedWithoutChangingCapabilities()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        var ship = Spawn(world, Vector2.Zero);
        Assert.That(ship.AbilitySelection.Entries, Is.EqualTo(new AlienFighterLoadout().SelectedAbilities));
        ship.AbilitySelection.Replace(Array.Empty<AbilitySelectionEntry>());
        Assert.That(ship.AbilitySet.Contains("shieldCapacityBoost"), Is.True);
        ship.Agent!.Step(world, abilities, 1);
        Assert.That(abilities.CaptureSequence(), Is.Zero);
        ship.AbilitySelection.Replace(new AlienFighterLoadout().SelectedAbilities);
        ship.Agent.Step(world, abilities, 2);
        Assert.That(ship.ShipRuntime.Shield.Capacity, Is.EqualTo(150));
        Assert.That(abilities.CaptureSequence(), Is.EqualTo(1));
    }

    [Test]
    public void RecyclingAppliesCurrentLoadoutSelection()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        var spawner = world.AgentSpawner;
        spawner.MaximumSpawnAmount = 1;
        spawner.Radius = 0;
        spawner.Request = new("alien_fighter", Vector2.Zero, 0, 2, new AlienFighterLoadout());
        spawner.Step(spawner.SpawnInterval / 1000);
        Assert.That(world.Entities, Has.Count.EqualTo(1));
        ShipController? original = null;
        foreach (var ship in world.Ships) original = ship;
        Assert.That(original, Is.Not.Null);
        Assert.That(original!.AbilitySelection.Entries, Has.Count.EqualTo(1));
        original.ShipRuntime.SetCondition(abilities.GameplayCatalogues.Conditions.GetById("dead"), true);
        spawner.Request = spawner.Request with { Loadout = new StartLoadout() };
        spawner.Step(spawner.SpawnInterval / 1000);
        Assert.That(world.Entities[original.EntityId], Is.SameAs(original));
        Assert.That(original.ShipRuntime.IsAlive, Is.True);
        Assert.That(original.AbilitySet.Contains("shieldCapacityBoost"), Is.True);
        Assert.That(original.AbilitySelection.Entries, Is.Empty);
        original.Agent!.Step(world, abilities, 1);
        Assert.That(abilities.CaptureSequence(), Is.Zero);
    }

    [TestCase("cooldown")]
    [TestCase("silenced")]
    [TestCase("already supported")]
    public void RepeatedIdleSupportChecksDoNotAllocate(string reason)
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        var ship = Spawn(world, Vector2.Zero);
        var companion = Spawn(world, new(0, 200));
        var controller = new AgentAbilityController(ship);
        if (reason == "cooldown") ship.ShipRuntime.StartAbilityCooldown("shieldCapacityBoost", 60);
        else if (reason == "silenced")
            ship.ShipRuntime.SetCondition(abilities.GameplayCatalogues.Conditions.GetById("silenced"), true);
        else
        {
            Assert.That(controller.TrySupport(world, abilities, 1), Is.True);
            Assert.That(controller.TrySupport(world, abilities, 2), Is.True);
        }
        for (var i = 0; i < 100; i++) controller.TrySupport(world, abilities, 3);
        var accepted = false;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++) accepted |= controller.TrySupport(world, abilities, 3);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(accepted, Is.False);
        Assert.That(allocated, Is.Zero);
        Assert.That(companion.ShipRuntime.ActiveBehaviours.Count, Is.EqualTo(reason == "already supported" ? 1 : 0));
    }

    [Test]
    public void EqualDistanceCompanionsUseOrdinalEntityIdentity()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        var ship = Spawn(world, Vector2.Zero);
        var first = Spawn(world, new(0, 200));
        var second = Spawn(world, new(0, -200));
        var otherSquad = Spawn(world, new(0, 100), 8);
        var chosen = string.CompareOrdinal(first.EntityId, second.EntityId) < 0 ? first : second;
        var unchosen = ReferenceEquals(chosen, first) ? second : first;
        var controller = new AgentAbilityController(ship);
        Assert.That(controller.TrySupport(world, abilities, 1), Is.True);
        Assert.That(controller.TrySupport(world, abilities, 2), Is.True);
        Assert.That(chosen.ShipRuntime.ActiveBehaviours, Has.Count.EqualTo(1));
        Assert.That(otherSquad.ShipRuntime.ActiveBehaviours, Is.Empty);
        Assert.That(unchosen.ShipRuntime.ActiveBehaviours, Is.Empty);
    }

    [Test]
    public void SquadMembershipFollowsInactivationRecyclingBindingAndRelease()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        var ship = Spawn(world, Vector2.Zero);
        var agent = ship.Agent!;
        Assert.That(world.SquadMembershipIndex.GetMembers(7).Length, Is.EqualTo(1));
        world.InactivateEntity(ship);
        Assert.That(world.SquadMembershipIndex.GetMembers(7).Length, Is.Zero);
        agent.Recycle(Vector2.Zero, 8);
        world.PublishEntity(ship);
        Assert.That(world.SquadMembershipIndex.GetMembers(7).Length, Is.Zero);
        Assert.That(world.SquadMembershipIndex.GetMembers(8).Length, Is.EqualTo(1));
        agent.AssignShip(null);
        Assert.That(world.SquadMembershipIndex.GetMembers(8).Length, Is.Zero);
        agent.AssignShip(ship);
        Assert.That(world.SquadMembershipIndex.GetMembers(8).Length, Is.EqualTo(1));
        ship.Free();
        Assert.That(world.SquadMembershipIndex.GetMembers(8).Length, Is.Zero);
        Assert.That(world.Entities, Is.Empty);
    }

    [Test]
    public void RestoredSquadsAreRegisteredForSupport()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        using var restoredContext = new TestWorldContext();
        var restored = restoredContext.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        var ship = Spawn(world, Vector2.Zero);
        var companion = Spawn(world, new(0, 200));
        restored.RestoreState(world.CaptureState(0, 0));
        Assert.That(restored.SquadMembershipIndex.GetMembers(7).Length, Is.EqualTo(2));
        var controller = new AgentAbilityController(restored.Entities[ship.EntityId]);
        Assert.That(controller.TrySupport(restored, abilities, 1), Is.True);
        Assert.That(controller.TrySupport(restored, abilities, 2), Is.True);
        Assert.That(restored.Entities[companion.EntityId].ShipRuntime.ActiveBehaviours, Has.Count.EqualTo(1));
        restored.Clear();
        Assert.That(restored.SquadMembershipIndex.GetMembers(7).Length, Is.Zero);
    }

    private static ShipController Spawn(GameWorld world, Vector2 position, int squad = 7) =>
        world.AgentSpawner.Spawn(new HostileSpawnRequest("alien_fighter", position, 0, 2, new AlienFighterLoadout()) { SquadId = squad });
}
