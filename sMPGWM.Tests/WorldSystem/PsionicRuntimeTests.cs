using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class PsionicRuntimeTests
{
    private static ShipController PrepareCaster(GameWorld world, string id, out AbilitySource source)
    {
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var player = world.Players[1];
        var caster = player.ControlledShip!;
        caster.GlobalPosition = new(1000, 1000);
        var equipment = caster.EquipmentController;
        var inventory = caster.InventoryController;
        const string key = "hightech_slot_1";
        var amplifier = ItemFixture.Place(world.ItemStore, equipment.ItemContainer, equipment.FindSlot(key), "psionic_amplifier");
        var skill = ItemFixture.Place(world.ItemStore, inventory.ItemContainer, 0, id);
        Assert.That(player.Transfer(new(0, ItemCellAddress.Inventory(0), skill.Id, ItemCellAddress.Equipment(key),
            amplifier.Id, inventory.Revision, equipment.Revision, RuntimeSlot: 0), 0), Is.EqualTo(TransferResult.Success));
        var ability = skill.GetAbility(0).AbilityId;
        caster.AbilitySelection.Replace([new(ability, AbilitySourceKind.Equipment, key)]);
        Assert.That(caster.AbilitySelection.TryGetSource(ability, out source), Is.True);
        caster.ShipRuntime.CommitConfiguration(0);
        for (var tick = 1; tick <= 100; tick++) caster.ShipRuntime.AdvanceResources(tick);
        return caster;
    }

    [Test]
    public void OrbCanDetonateInFlightWithoutRetargetingPayingAgainOrHittingItsDestination()
    {
        using var context = new TestWorldContext(new StartLoadout());
        var data = GameplayDefinitions.Current;
        using var abilities = new AbilityRuntime(data);
        var world = context.GameWorld;
        const string id = "disruptiveExplosion";
        var ship = PrepareCaster(world, "psionic_runtime_disruptive_explosion", out var source);
        var caster = ship.ShipRuntime;
        var origin = ship.GlobalPosition + Vector2.Up * 48;
        var destination = origin + Vector2.Right * 540;
        var centre = origin + Vector2.Right * 200;
        ShipRuntime Spawn(int peer, Vector2 position, int faction)
        {
            world.ApproveSpawn(peer, PlayerStartupData.Create());
            var other = world.Players[peer].ControlledShip!;
            other.GlobalPosition = position;
            other.ShipRuntime.SetFaction(faction);
            return other.ShipRuntime;
        }
        var near = Spawn(2, centre, 2);
        var edge = Spawn(3, centre + Vector2.Up * 200, 2);
        var outside = Spawn(4, centre + Vector2.Down * 201, 2);
        var far = Spawn(5, destination, 2);
        var ally = Spawn(6, centre, caster.FactionId);
        var energy = caster.Energy.Current;
        AbilityActivationResult Use(long tick, Vector2? point = null) =>
            ship.RequestAbility(abilities, id, source, ship, tick, world, point);
        Assert.That(Use(100), Is.EqualTo(AbilityActivationResult.InvalidGameplayValues));
        Assert.That(Use(100, ship.GlobalPosition + Vector2.Right * 601), Is.EqualTo(AbilityActivationResult.OutOfRange));
        Assert.That(Use(100, destination), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(Use(101, centre), Is.EqualTo(AbilityActivationResult.Busy));
        Assert.That(world.Projectiles.Count, Is.Zero);
        Assert.That(world.Orbs, Has.Count.EqualTo(1));
        var orb = world.Orbs[0];
        Assert.That(orb.LaunchPosition, Is.EqualTo(origin));
        Assert.That(orb.PositionAt(115, orb.Effect(data)), Is.EqualTo(centre));
        Assert.That(near.IsDisrupted, Is.False);
        Assert.That(caster.Energy.Current, Is.EqualTo(energy - 20));
        Assert.That(caster.AbilityDeadline(id, source), Is.Zero);
        Assert.That(caster.TrySpendEnergy(caster.Energy.Current), Is.True);
        ship.GlobalPosition += Vector2.Left * 1200;
        Assert.That(Use(115), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(caster.AbilityDeadline(id, source), Is.EqualTo(355));
        Assert.That(Use(116), Is.EqualTo(AbilityActivationResult.OnCooldown));
        Assert.That(world.Orbs[0].PositionAt(140, orb.Effect(data)), Is.EqualTo(centre));
        foreach (var hit in new[] { near, edge })
        {
            Assert.That(hit.IsDisrupted, Is.True);
            Assert.That(hit.ActiveBehaviours[0].Deadline, Is.EqualTo(205));
            Assert.That(hit.Health.Current, Is.EqualTo(hit.Health.Capacity));
        }
        foreach (var missed in new[] { outside, far, ally, caster })
            Assert.That(missed.IsDisrupted, Is.False);
        world.StepOrbs(abilities, 175);
        Assert.That(world.Orbs, Is.Empty);
    }

    [Test]
    public void OrbIgnoresContactHoldsPositionAndExplodesFiveSecondsFromLaunchAcrossRestoration()
    {
        using var context = new TestWorldContext(new StartLoadout());
        var data = GameplayDefinitions.Current;
        using var abilities = new AbilityRuntime(data);
        var world = context.GameWorld;
        var caster = PrepareCaster(world, "psionic_runtime_disruptive_explosion", out var source);
        var destination = caster.GlobalPosition + Vector2.Right * 600;
        world.ApproveSpawn(2, PlayerStartupData.Create());
        var target = world.Players[2].ControlledShip!;
        target.ShipRuntime.SetFaction(2);
        target.GlobalPosition = caster.GlobalPosition.Lerp(destination, .5f);
        const string id = "disruptiveExplosion";
        Assert.That(caster.RequestAbility(abilities, id, source, caster, 100, world, destination),
            Is.EqualTo(AbilityActivationResult.Accepted));
        using var simulation = new GameplaySimulation(world, abilities);
        for (var tick = 101; tick <= 160; tick++) simulation.Step(tick, _ => false, (_, _, _) => Assert.Fail());
        var orb = world.Orbs[0];
        Assert.That(orb.PositionAt(160, orb.Effect(data)), Is.EqualTo(destination));
        Assert.That(orb.Active, Is.True);
        Assert.That(target.ShipRuntime.IsDisrupted, Is.False);
        target.GlobalPosition = destination;
        var state = simulation.CaptureState(160);
        using var restored = new TestWorldContext();
        restored.GameWorld.RestoreState(state);
        using var resumed = new AbilityRuntime(data);
        resumed.RestoreSequence(state.AbilitySequence);
        using var after = new GameplaySimulation(restored.GameWorld, resumed);
        var victim = restored.GameWorld.Entities[target.EntityId].ShipRuntime;
        var owner = restored.GameWorld.Entities[caster.EntityId].ShipRuntime;
        for (var tick = 161; tick <= 399; tick++) after.Step(tick, _ => false, (_, _, _) => Assert.Fail());
        Assert.That(victim.IsDisrupted, Is.False);
        Assert.That(owner.AbilityDeadline(id, source), Is.Zero);
        after.Step(400, _ => false, (_, _, _) => Assert.Fail());
        Assert.That(restored.GameWorld.Orbs[0].DetonationTick, Is.EqualTo(400));
        Assert.That(owner.AbilityDeadline(id, source), Is.EqualTo(640));
        Assert.That(victim.IsDisrupted, Is.True);
        Assert.That(victim.ActiveBehaviours[0].SourceId, Is.EqualTo(EffectSource.Runtime));
        Assert.That(victim.ActiveBehaviours[0].Deadline, Is.EqualTo(490));
        after.Step(401, _ => false, (_, _, _) => Assert.Fail());
        Assert.That(victim.ActiveBehaviours[0].Deadline, Is.EqualTo(490));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void OnlyManualOrbDetonationRevealsACloakedCaster(bool manual)
    {
        using var context = new TestWorldContext(new StartLoadout());
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var world = context.GameWorld;
        var caster = PrepareCaster(world, "psionic_runtime_disruptive_explosion", out var source);
        const string id = "disruptiveExplosion";
        Assert.That(caster.RequestAbility(abilities, id, source, caster, 100, world, caster.GlobalPosition),
            Is.EqualTo(AbilityActivationResult.Accepted));
        var runtime = caster.ShipRuntime;
        runtime.StartCloak("cloak", 101, 40, 360, 1, null);
        if (manual)
            Assert.That(caster.RequestAbility(abilities, id, source, caster, 102, world), Is.EqualTo(AbilityActivationResult.Accepted));
        else
            world.StepOrbs(abilities, 400);
        Assert.That(runtime.IsCloaked, Is.EqualTo(!manual));
        Assert.That(runtime.AbilityDeadline(id, source), Is.EqualTo(manual ? 342 : 640));
    }

    [Test]
    public void RemovingTheRuntimeDuringFlightDoesNotAvoidItsCooldown()
    {
        using var context = new TestWorldContext(new StartLoadout());
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var world = context.GameWorld;
        var caster = PrepareCaster(world, "psionic_runtime_disruptive_explosion", out var source);
        const string id = "disruptiveExplosion";
        Assert.That(caster.RequestAbility(abilities, id, source, caster, 100, world, caster.GlobalPosition),
            Is.EqualTo(AbilityActivationResult.Accepted));
        var equipment = caster.EquipmentController;
        var inventory = caster.InventoryController;
        var amplifier = equipment.EquipmentSnapshot.Slots[equipment.FindSlot(source.Key)]!;
        Assert.That(world.Players[1].Transfer(new(0, ItemCellAddress.Equipment(source.Key), amplifier.Id,
            ItemCellAddress.Inventory(0), null, inventory.Revision, equipment.Revision, RuntimeSlot: 0), 101),
            Is.EqualTo(TransferResult.Success));
        world.StepOrbs(abilities, 400);
        var provider = inventory.InventorySnapshot.Slots[0]!;
        Assert.That(provider.Id.Value, Is.EqualTo(source.Entity));
        Assert.That(provider.CooldownDeadlineTicks[0], Is.EqualTo(640));
        Assert.That(caster.ShipRuntime.Deadline(id, source.Entity), Is.Zero);
    }

    [Test]
    public void PointCastingValidatesFiniteCoordinatesRangeAndSelfBeforeChargingTheRuntime()
    {
        using var context = new TestWorldContext(new StartLoadout());
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var world = context.GameWorld;
        var caster = PrepareCaster(world, "psionic_runtime_psionic_drain", out var source);
        var destination = caster.GlobalPosition + Vector2.Right * 600;
        var other = world.AgentSpawner.Spawn("alien_fighter", destination, 0, 2);
        AbilityActivationResult Cast(Vector2? point, ShipController recipient) =>
            caster.RequestAbility(abilities, "psionic_drain", source, recipient, 100, world, point);
        var energy = caster.ShipRuntime.Energy.Current;
        Assert.That(Cast(null, caster), Is.EqualTo(AbilityActivationResult.InvalidGameplayValues));
        Assert.That(Cast(new(float.NaN, 0), caster), Is.EqualTo(AbilityActivationResult.InvalidGameplayValues));
        Assert.That(Cast(new(0, float.PositiveInfinity), caster), Is.EqualTo(AbilityActivationResult.InvalidGameplayValues));
        Assert.That(Cast(destination, other), Is.EqualTo(AbilityActivationResult.InvalidGameplayValues));
        Assert.That(Cast(destination + Vector2.Right, caster), Is.EqualTo(AbilityActivationResult.OutOfRange));
        Assert.That(caster.ShipRuntime.Energy.Current, Is.EqualTo(energy));
        Assert.That(world.Areas, Is.Empty);
        Assert.That(Cast(destination, caster), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(Cast(destination, caster), Is.EqualTo(AbilityActivationResult.OnCooldown));
        Assert.That(caster.ShipRuntime.Energy.Current, Is.EqualTo(energy - 25));
        Assert.That(world.Areas, Has.Count.EqualTo(1));
        Assert.That(world.Areas[0].Centre, Is.EqualTo(destination));
        Assert.That(world.Areas[0].Deadline, Is.EqualTo(400));
        Assert.That(world.Areas[0].SourceId, Is.EqualTo(EffectSource.Runtime));
        AreaEffectSimulation.StepTemporary(world, abilities, 101);
        var target = other.ShipRuntime;
        Assert.That(target.ActiveBehaviours[0].SourceId, Is.EqualTo(EffectSource.Runtime));
        Assert.That(abilities.Cast("purge", new(target, target, 0), 102), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(target.ActiveBehaviours, Is.Empty);
    }

    [Test]
    public void DroneChargeUsesItsOwnPrimaryAndCollateralCategoriesAfterRestoration()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "consumable.yml") return;
            var item = GameplayTestData.Find((JArray)document["Items"]!, "repair_drone");
            item["Abilities"]![0]!["AbilityId"] = "delayedExplosion";
            item["Targets"] = new JArray("Neutral");
            item["AffectedTargets"] = new JArray("Self", "Allied");
        });
        using var context = new TestWorldContext(new StartLoadout());
        using var abilities = new AbilityRuntime(data);
        var world = context.GameWorld;
        abilities.Bind(world);
        ShipController Spawn(int peer, int faction)
        {
            world.ApproveSpawn(peer, PlayerStartupData.Create());
            var ship = world.Players[peer].ControlledShip!;
            ship.GlobalPosition = new Vector2(1000 + 30 * peer, 1000);
            ship.ShipRuntime.SetFaction(faction);
            ship.ShipRuntime.CommitConfiguration(0);
            ship.ShipRuntime.SetShieldCurrent(ship.ShipRuntime.Shield.Capacity);
            return ship;
        }
        var caster = Spawn(1, 1);
        var carrier = Spawn(2, 0);
        var enemy = Spawn(3, 2);
        Spawn(4, 1);
        Spawn(5, 0);
        var drone = new ItemEntity(ItemEntityId.Create(), data.Items.GetById("repair_drone"), 1);
        AbilityActivationResult Cast(ShipController ship) =>
            abilities.ActivateEntry(drone.GetAbility(0), new(caster.ShipRuntime, ship.ShipRuntime,
                caster.GlobalPosition.DistanceSquaredTo(ship.GlobalPosition)) { Origin = caster, Recipient = ship }, 0, 1, drone, 0);
        Assert.That(Cast(enemy), Is.EqualTo(AbilityActivationResult.InvalidTarget));
        Assert.That(Cast(carrier), Is.EqualTo(AbilityActivationResult.Accepted));
        var saved = world.CaptureState(1, abilities.CaptureSequence());
        using var restored = new TestWorldContext();
        using var resumed = new AbilityRuntime(data);
        restored.GameWorld.RestoreState(saved);
        resumed.RestoreSequence(saved.AbilitySequence);
        resumed.Bind(restored.GameWorld);
        ShipRuntime Runtime(int peer) => restored.GameWorld.Players[peer].ControlledShip!.ShipRuntime;
        var charge = Runtime(2).ActiveBehaviours[0];
        Assert.That(charge.AffectedTargets, Is.EqualTo(TargetCategories.Self | TargetCategories.Allied));
        Assert.That(resumed.Cast("purge", new(Runtime(1), Runtime(2), 0), 2), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(Runtime(2).ActiveBehaviours[0], Is.EqualTo(charge));
        Runtime(2).CommitConfiguration(charge.Deadline);
        foreach (var peer in new[] { 1, 2, 4 }) Assert.That(Runtime(peer).Shield.Current, Is.LessThan(Runtime(peer).Shield.Capacity));
        foreach (var peer in new[] { 3, 5 }) Assert.That(Runtime(peer).Shield.Current, Is.EqualTo(Runtime(peer).Shield.Capacity));
    }

    [TestCase("expiry")]
    [TestCase("purge")]
    [TestCase("death")]
    public void RestoredChargeFollowsCarrierAndUsesOriginalFactionOnlyOnNaturalExpiry(string reason)
    {
        using var context = new TestWorldContext(new StartLoadout());
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var world = context.GameWorld;
        var caster = PrepareCaster(world, "psionic_runtime_delayed_explosion", out var source);
        var faction = caster.ShipRuntime.FactionId;
        var origin = caster.GlobalPosition + Vector2.Right * 300;
        var centre = origin + Vector2.Right * 500;
        ShipController Spawn(int peer, int team, Vector2 position)
        {
            world.ApproveSpawn(peer, PlayerStartupData.Create());
            var ship = world.Players[peer].ControlledShip!;
            ship.GlobalPosition = position;
            ship.ShipRuntime.SetFaction(team);
            ship.ShipRuntime.CommitConfiguration(100);
            ship.ShipRuntime.SetShieldCurrent(ship.ShipRuntime.Shield.Capacity);
            return ship;
        }
        var carrier = Spawn(2, 2, origin);
        Spawn(3, 2, centre + Vector2.Up * 200);
        Spawn(4, faction, centre);
        Spawn(5, 2, centre + Vector2.Down * 201);
        Assert.That(caster.RequestAbility(abilities, "delayedExplosion", source, carrier, 100, world),
            Is.EqualTo(AbilityActivationResult.Accepted));
        caster.ShipRuntime.SetFaction(2);
        carrier.GlobalPosition = centre;
        var before = carrier.ShipRuntime.Shield.Current;
        Assert.That(before, Is.Positive);
        using var restored = new TestWorldContext();
        using var resumed = new AbilityRuntime(GameplayDefinitions.Current);
        var saved = world.CaptureState(160, abilities.CaptureSequence());
        restored.GameWorld.RestoreState(saved);
        resumed.RestoreSequence(saved.AbilitySequence);
        resumed.Bind(restored.GameWorld);
        ShipRuntime Runtime(int peer) => restored.GameWorld.Players[peer].ControlledShip!.ShipRuntime;
        var target = Runtime(2);
        var charge = target.ActiveBehaviours[0];
        Assert.That(charge.CasterId, Is.EqualTo(caster.EntityId));
        Assert.That(charge.Faction, Is.EqualTo(faction));
        Assert.That(charge.Deadline, Is.EqualTo(220));
        Assert.That(Runtime(1).Energy.Current, Is.EqualTo(caster.ShipRuntime.Energy.Current));
        target.ShipEffectState.Runtime = resumed;
        if (reason == "death") target.SetHealthCurrent(0);
        if (reason == "purge")
            Assert.That(resumed.Cast("purge", new(target, target, 0), 200), Is.EqualTo(AbilityActivationResult.Accepted));
        target.CommitConfiguration(219);
        Assert.That(Runtime(3).Shield.Current, Is.EqualTo(before));
        target.CommitConfiguration(220);
        Assert.That(target.ActiveBehaviours, Is.Empty);
        Assert.That(Runtime(4).Shield.Current, Is.EqualTo(before));
        Assert.That(Runtime(5).Shield.Current, Is.EqualTo(before));
        if (reason == "expiry")
        {
            carrier.ShipRuntime.ResolveDamage(GameplayDefinitions.Current.DamageSources.GetById("explosive").CreateRequest(100));
            foreach (var hit in new[] { target, Runtime(3) })
            {
                Assert.That(hit.Shield.Current, Is.EqualTo(carrier.ShipRuntime.Shield.Current));
                Assert.That(hit.Health.Current, Is.EqualTo(carrier.ShipRuntime.Health.Current));
            }
        }
        else Assert.That(Runtime(3).Shield.Current, Is.EqualTo(before));
    }
}
