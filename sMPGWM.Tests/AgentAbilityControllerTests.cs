using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class AgentAbilityControllerTests
{
    [Test]
    public void EquipmentSupportInterruptsFireForSelfThenCompanionAndDoesNotRefreshActiveBuffs()
    {
        var world = CreateWorld();
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        try
        {
            world.ApproveSpawn(1, new("fighter"));
            world.Players[1].ControlledShip!.GlobalPosition = new(400, 0);
            var ship = Spawn(world, Vector2.Zero);
            var companion = Spawn(world, new(0, 200));
            ship.Agent!.Step(world, abilities, 1);
            Assert.That(ship.Runtime.Shield.Capacity, Is.EqualTo(150));
            Assert.That(companion.Runtime.ActiveBehaviours, Is.Empty);
            Assert.That(ship.InputState.FireMask, Is.Zero);
            ship.Agent.Step(world, abilities, 2);
            Assert.That(companion.Runtime.Shield.Capacity, Is.EqualTo(150));
            Assert.That(ship.InputState.FireMask, Is.Zero);
            var selfBuff = ship.Runtime.ActiveBehaviours[0];
            var companionBuff = companion.Runtime.ActiveBehaviours[0];
            ship.Agent.Step(world, abilities, 3);
            companion.Agent!.Step(world, abilities, 3);
            Assert.That(ship.InputState.FireMask, Is.EqualTo(1));
            Assert.That(ship.Runtime.ActiveBehaviours[0], Is.EqualTo(selfBuff));
            Assert.That(companion.Runtime.ActiveBehaviours[0], Is.EqualTo(companionBuff));
            Assert.That(abilities.CaptureSequence(), Is.EqualTo(2));
        }
        finally { world.Free(); }
    }

    [TestCase("out of range")]
    [TestCase("dead")]
    [TestCase("hostile")]
    [TestCase("other squad")]
    [TestCase("no squad")]
    public void CompanionMustBeLivingInRangeAndInTheSameSquad(string rejection)
    {
        var world = CreateWorld();
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        try
        {
            var ship = Spawn(world, Vector2.Zero, rejection == "no squad" ? 0 : 7);
            var companion = Spawn(world, new(0, 200), rejection == "other squad" ? 8 : 7);
            if (rejection == "out of range") companion.GlobalPosition = new(601, 0);
            if (rejection == "dead") companion.Runtime.SetCondition(abilities.Definitions.Conditions.GetById("dead"), true);
            if (rejection == "hostile") companion.Runtime.SetFaction(3);
            ship.Agent!.Step(world, abilities, 1);
            ship.Agent.Step(world, abilities, 2);
            Assert.That(ship.Runtime.ActiveBehaviours, Has.Count.EqualTo(1));
            Assert.That(companion.Runtime.ActiveBehaviours, Is.Empty);
            Assert.That(abilities.CaptureSequence(), Is.EqualTo(1));
        }
        finally { world.Free(); }
    }

    [TestCase("replica")]
    [TestCase("silenced")]
    [TestCase("dead")]
    [TestCase("unequipped")]
    [TestCase("unselected")]
    public void IneligibleAgentDoesNotActivate(string rejection)
    {
        var world = CreateWorld();
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        try
        {
            var ship = Spawn(world, Vector2.Zero);
            if (rejection == "unselected") ship.AbilitySelection.Replace(Array.Empty<AbilitySelectionEntry>());
            if (rejection == "replica") world.AuthoritativeItems = false;
            if (rejection is "silenced" or "dead")
                ship.Runtime.SetCondition(abilities.Definitions.Conditions.GetById(rejection), true);
            if (rejection == "unequipped")
            {
                var equipment = ship.Equipment;
                var index = equipment.FindSlot("shield_generator");
                var generator = equipment.Snapshot.Slots[index]!;
                Assert.That(world.Items.TransferItem(generator.Id, new(equipment.Container.Id, index),
                    new(ship.Inventory.Container.Id, 0), equipment.Revision, ship.Inventory.Revision), Is.EqualTo(TransferResult.Success));
            }
            ship.Agent!.Step(world, abilities, 1);
            Assert.That(ship.Runtime.ActiveBehaviours, Is.Empty);
            Assert.That(abilities.CaptureSequence(), Is.Zero);
        }
        finally { world.Free(); }
    }

    [Test]
    public void SimulationExecutesAgentAbilitiesAndReappliesOnlyAfterExpiration()
    {
        var world = CreateWorld();
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var simulation = new GameplaySimulation(world, abilities);
        try
        {
            var ship = Spawn(world, Vector2.Zero);
            simulation.Step(1, _ => true, (_, _, _) => { });
            var original = ship.Runtime.ActiveBehaviours[0];
            simulation.Step(2, _ => true, (_, _, _) => { });
            Assert.That(ship.Runtime.ActiveBehaviours[0], Is.EqualTo(original));
            simulation.Step(original.Deadline, _ => true, (_, _, _) => { });
            Assert.That(ship.Runtime.ActiveBehaviours, Has.Count.EqualTo(1));
            Assert.That(ship.Runtime.ActiveBehaviours[0].RuntimeId, Is.Not.EqualTo(original.RuntimeId));
        }
        finally { world.Free(); }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SimulationRunsSupportOnlyOnHostAndBothAgentsObserveAcceptedBuffs(bool authoritative)
    {
        var world = CreateWorld();
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var simulation = new GameplaySimulation(world, abilities);
        try
        {
            var first = Spawn(world, Vector2.Zero);
            var second = Spawn(world, new(0, 200));
            world.AuthoritativeItems = authoritative;
            simulation.Step(1, _ => true, (_, _, _) => { });
            simulation.Step(2, _ => true, (_, _, _) => { });
            Assert.That(first.Runtime.ActiveBehaviours, Has.Count.EqualTo(authoritative ? 1 : 0));
            Assert.That(second.Runtime.ActiveBehaviours, Has.Count.EqualTo(authoritative ? 1 : 0));
            Assert.That(abilities.CaptureSequence(), Is.EqualTo(authoritative ? 2 : 0));
        }
        finally { world.Free(); }
    }

    [Test]
    public void ControllerRejectsAnotherShipsAbilitySet()
    {
        var world = CreateWorld();
        try
        {
            var first = Spawn(world, Vector2.Zero);
            var second = Spawn(world, new(0, 200));
            Assert.Throws<ArgumentException>(() => new AgentAbilityController(first, second.Abilities, [new("shieldCapacityBoost")]));
        }
        finally { world.Free(); }
    }

    [Test]
    public void LoadoutSelectionCanBeRemovedAndReselectedWithoutChangingCapabilities()
    {
        var world = CreateWorld();
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        try
        {
            var ship = Spawn(world, Vector2.Zero);
            Assert.That(ship.AbilitySelection.Entries, Is.EqualTo(new AlienFighterLoadout().SelectedAbilities));
            ship.AbilitySelection.Replace(Array.Empty<AbilitySelectionEntry>());
            Assert.That(ship.Abilities.Contains("shieldCapacityBoost"), Is.True);
            ship.Agent!.Step(world, abilities, 1);
            Assert.That(abilities.CaptureSequence(), Is.Zero);
            ship.AbilitySelection.Replace(new AlienFighterLoadout().SelectedAbilities);
            ship.Agent.Step(world, abilities, 2);
            Assert.That(ship.Runtime.Shield.Capacity, Is.EqualTo(150));
            Assert.That(abilities.CaptureSequence(), Is.EqualTo(1));
        }
        finally { world.Free(); }
    }

    [Test]
    public void RecyclingAppliesCurrentLoadoutSelection()
    {
        var world = CreateWorld();
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        try
        {
            var spawner = world.Spawning;
            spawner.MaximumSpawnAmount = 1;
            spawner.Radius = 0;
            spawner.Request = new("alien_fighter", Vector2.Zero, 0, 2, new AlienFighterLoadout());
            spawner.Step(spawner.SpawnInterval / 1000);
            ShipController? original = null;
            foreach (var ship in world.Ships) original = ship;
            Assert.That(original, Is.Not.Null);
            Assert.That(original!.AbilitySelection.Entries, Has.Count.EqualTo(1));
            original.Runtime.SetCondition(abilities.Definitions.Conditions.GetById("dead"), true);
            spawner.Request = spawner.Request with { Loadout = new StartLoadout() };
            spawner.Step(spawner.SpawnInterval / 1000);
            Assert.That(world.Entities[original.EntityId], Is.SameAs(original));
            Assert.That(original.Runtime.IsAlive, Is.True);
            Assert.That(original.Abilities.Contains("shieldCapacityBoost"), Is.True);
            Assert.That(original.AbilitySelection.Entries, Is.Empty);
            original.Agent!.Step(world, abilities, 1);
            Assert.That(abilities.CaptureSequence(), Is.Zero);
        }
        finally { world.Free(); }
    }

    private static GameWorld CreateWorld()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        return world;
    }

    private static ShipController Spawn(GameWorld world, Vector2 position, int squad = 7) =>
        world.Spawning.Spawn(new HostileSpawnRequest("alien_fighter", position, 0, 2, new AlienFighterLoadout()) { SquadId = squad });
}
