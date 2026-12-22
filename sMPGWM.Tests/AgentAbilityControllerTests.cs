using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class AgentAbilityControllerTests
{
    [Test]
    public void EnemySupportInterruptsFireOnlyOnCastAndUsesItsOwnCooldown()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        world.ApproveSpawn(1, new("fighter"));
        world.Players[1].ControlledShip!.GlobalPosition = new(400, 0);
        var ship = Spawn(world, Vector2.Zero);
        var companion = Spawn(world, new(0, 200));
        ship.Agent!.Step(world);
        const int castTick = SimulationTiming.StepsPerSecond;
        ship.Agent.Step(world, abilities, castTick);
        Assert.That(ship.ShipRuntime.Shield.Capacity, Is.EqualTo(150));
        Assert.That(companion.ShipRuntime.ActiveBehaviours, Is.Empty);
        Assert.That(ship.ShipInputState.FireMask, Is.Zero);
        Assert.That(ship.ShipRuntime.Energy.Capacity, Is.EqualTo(20));
        Assert.That(ship.ShipRuntime.Energy.Current, Is.EqualTo(15));
        var deadline = castTick + 30 * SimulationTiming.StepsPerSecond;
        Assert.That(ship.ShipRuntime.IsEnemyAbilityOnCooldown("shieldCapacityBoost", deadline - 1), Is.True);
        Assert.That(ship.ShipRuntime.IsEnemyAbilityOnCooldown("shieldCapacityBoost", deadline), Is.False);
        var selfBuff = ship.ShipRuntime.ActiveBehaviours[0];
        Assert.That(selfBuff.CasterId, Is.EqualTo(ship.EntityId));
        ship.Agent.Step(world, abilities, castTick + 1);
        Assert.That(companion.ShipRuntime.ActiveBehaviours, Is.Empty);
        Assert.That(ship.ShipInputState.FireMask, Is.EqualTo(1));
        Assert.That(ship.ShipRuntime.ActiveBehaviours[0], Is.EqualTo(selfBuff));
        Assert.That(abilities.CaptureSequence(), Is.EqualTo(1));
    }

    [Test]
    public void UnaffordableSupportDoesNotSpendOrStartACooldownAndRetriesWhenCharged()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        var ship = Spawn(world, Vector2.Zero);
        Assert.That(ship.ShipRuntime.TrySpendEnergy(16), Is.True);
        ship.Agent!.Step(world, abilities, 1);
        Assert.That(ship.ShipRuntime.ActiveBehaviours, Is.Empty);
        Assert.That(ship.ShipRuntime.AbilityCooldowns, Is.Empty);
        Assert.That(ship.ShipRuntime.Energy.Current, Is.EqualTo(4));
        ship.ShipRuntime.AdvanceResources(2);
        ship.ShipRuntime.AdvanceResources(3);
        var charged = ship.ShipRuntime.Energy.Current;
        ship.Agent.Step(world, abilities, 3);
        Assert.That(ship.ShipRuntime.Energy.Current, Is.EqualTo(charged - 5).Within(1e-10));
        Assert.That(ship.ShipRuntime.ActiveBehaviours, Has.Count.EqualTo(1));
        Assert.That(ship.ShipRuntime.AbilityCooldowns, Has.Count.EqualTo(1));
    }

    [Test]
    public void AgentAlreadyShieldedByAnAllySupportsItsCompanionWithoutRefreshingItself()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        var ship = Spawn(world, Vector2.Zero);
        var companion = Spawn(world, new(0, 200));
        Assert.That(CompanionsOnly(companion).TrySupport(world, abilities, 1), Is.True);
        var original = ship.ShipRuntime.ActiveBehaviours[0];
        Assert.That(ship.ShipRuntime.AbilityCooldowns, Is.Empty);
        ship.Agent!.Step(world, abilities, 2);
        Assert.That(companion.ShipRuntime.Shield.Capacity, Is.EqualTo(150));
        Assert.That(ship.ShipRuntime.ActiveBehaviours[0], Is.EqualTo(original));
        Assert.That(abilities.CaptureSequence(), Is.EqualTo(2));
    }

    [Test]
    public void SupportIgnoresIneligibleCompanionsThenAcceptsAnAllyEnteringRange()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        var ship = Spawn(world, Vector2.Zero);
        var controller = CompanionsOnly(ship);
        var dead = Spawn(world, new(0, 50));
        dead.ShipRuntime.SetCondition(abilities.GameplayCatalogues.Conditions.GetById("dead"), true);
        var hostile = Spawn(world, new(0, 100));
        hostile.ShipRuntime.SetFaction(3);
        var companion = Spawn(world, new(601, 0));
        Assert.That(controller.TrySupport(world, abilities, 1), Is.False);
        Assert.That(abilities.CaptureSequence(), Is.Zero);
        companion.GlobalPosition = new(0, 200);
        Assert.That(controller.TrySupport(world, abilities, 2), Is.True);
        Assert.That(companion.ShipRuntime.ActiveBehaviours, Has.Count.EqualTo(1));
        Assert.That(dead.ShipRuntime.ActiveBehaviours, Is.Empty);
        Assert.That(hostile.ShipRuntime.ActiveBehaviours, Is.Empty);
    }

    [Test]
    public void IneligibleAgentDoesNotActivate()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        var ship = Spawn(world, Vector2.Zero);
        var tick = 0;
        foreach (var id in new[] { "silenced", "disrupted", "disabled", "dead" })
        {
            var condition = abilities.GameplayCatalogues.Conditions.GetById(id);
            ship.ShipRuntime.SetCondition(condition, true);
            ship.Agent!.Step(world, abilities, ++tick);
            Assert.That(ship.ShipRuntime.ActiveBehaviours, Is.Empty, id);
            Assert.That(abilities.CaptureSequence(), Is.Zero, id);
            if (id != "dead") ship.ShipRuntime.SetCondition(condition, false);
        }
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
    public void ControllerRequiresAnEnemyDefinition()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        Assert.Throws<ArgumentException>(() => new AgentAbilityController(world.Players[1].ControlledShip!));
    }

    [Test]
    public void PolicyCannotGrantAnAbilityOutsideTheEnemyDefinition()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        var ship = Spawn(world, Vector2.Zero);
        var controller = new AgentAbilityController(ship, [new("raiseHealth")]);
        var self = new AbilityActivationContext(ship.ShipRuntime, ship.ShipRuntime, 0);
        Assert.That(controller.TrySupport(world, abilities, 1), Is.False);
        Assert.That(abilities.Activate("raiseHealth", self, 1), Is.EqualTo(AbilityActivationResult.AbilityNotGranted));
        Assert.That(abilities.CaptureSequence(), Is.Zero);
        ship.Agent!.Step(world, abilities, 2);
        Assert.That(ship.ShipRuntime.Shield.Capacity, Is.EqualTo(150));
        Assert.That(abilities.CaptureSequence(), Is.EqualTo(1));
    }

    [Test]
    public void RecyclingRestoresEnemyAbilitiesAndClearsCooldowns()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        var spawner = world.AgentSpawner;
        spawner.MaximumSpawnAmount = 1;
        spawner.Radius = 0;
        spawner.Request = new(GameplayTestData.SupportFighterId, Vector2.Zero, 0, 2);
        spawner.Step(spawner.SpawnInterval / 1000);
        Assert.That(world.Entities, Has.Count.EqualTo(1));
        ShipController? original = null;
        foreach (var ship in world.Ships) original = ship;
        Assert.That(original, Is.Not.Null);
        original!.Agent!.Step(world, abilities, 1);
        Assert.That(original.ShipRuntime.AbilityCooldowns, Has.Count.EqualTo(1));
        original.ShipRuntime.SetCondition(abilities.GameplayCatalogues.Conditions.GetById("dead"), true);
        spawner.Step(spawner.SpawnInterval / 1000);
        Assert.That(world.Entities[original.EntityId], Is.SameAs(original));
        Assert.That(original.ShipRuntime.IsAlive, Is.True);
        Assert.That(original.ShipRuntime.AbilityCooldowns, Is.Empty);
        original.Agent!.Step(world, abilities, 2);
        Assert.That(abilities.CaptureSequence(), Is.EqualTo(2));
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
        var controller = CompanionsOnly(ship);
        if (reason == "cooldown") ship.ShipRuntime.StartAbilityCooldown("shieldCapacityBoost", 60, 0);
        else if (reason == "silenced")
            ship.ShipRuntime.SetCondition(abilities.GameplayCatalogues.Conditions.GetById("silenced"), true);
        else
        {
            companion.Agent!.Step(world, abilities, 1);
            Assert.That(ship.ShipRuntime.AbilityCooldowns, Is.Empty);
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
        var controller = CompanionsOnly(ship);
        Assert.That(controller.TrySupport(world, abilities, 1), Is.True);
        Assert.That(controller.TrySupport(world, abilities, 2), Is.False);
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
        var controller = CompanionsOnly(restored.Entities[ship.EntityId]);
        Assert.That(controller.TrySupport(restored, abilities, 1), Is.True);
        Assert.That(controller.TrySupport(restored, abilities, 2), Is.False);
        Assert.That(restored.Entities[companion.EntityId].ShipRuntime.ActiveBehaviours, Has.Count.EqualTo(1));
        restored.Clear();
        Assert.That(restored.SquadMembershipIndex.GetMembers(7).Length, Is.Zero);
    }

    private static AgentAbilityController CompanionsOnly(ShipController ship) =>
        new(ship, [new("shieldCapacityBoost", TargetSelf: false)]);

    private static ShipController Spawn(GameWorld world, Vector2 position, int squad = 7) =>
        world.AgentSpawner.Spawn(new HostileSpawnRequest(GameplayTestData.SupportFighterId, position, 0, 2) { SquadId = squad });
}
