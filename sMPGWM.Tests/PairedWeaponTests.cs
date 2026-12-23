using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class PairedWeaponTests
{
    [Test]
    public void UnchangedPairedFireHudAndInventoryRefreshesAllocateNothing()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.BindLocalPeer(1);
        var (ship, left, right) = Fit(context, "laser_mk2", "laser_mk1");
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var simulation = Simulation(context, abilities);
        simulation.Step(0, _ => true);
        Assert.That(left.Sequence, Is.EqualTo(1));
        Assert.That(right.Sequence, Is.EqualTo(1));
        var network = new NetworkManager { GameWorld = world };
        var hud = GD.Load<PackedScene>("res://scenes/ui/player_hud/player_stats_panel.tscn").Instantiate<PlayerStatsPanel>();
        var tabs = GD.Load<PackedScene>("res://scenes/ui/base/equipment_container.tscn").Instantiate<EquipmentContainer>();
        try
        {
            world.AddChild(hud);
            world.AddChild(tabs);
            hud.Bind(network);
            tabs.Stats.Bind(ship);
            tabs.CurrentTab = 4;
            Assert.That(tabs.Stats.IsProcessing(), Is.True);
            hud._Process(0);
            tabs.Stats._Process(0);
            Assert.That(ShipEnergyUsage.FiringDemand(ship.ShipRuntime, ship.EquipmentController.EquipmentSnapshot, ship.WeaponInput), Is.EqualTo(24));
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++)
            {
                hud._Process(0);
                tabs.Stats._Process(0);
            }
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.Zero);
        }
        finally
        {
            tabs.Free();
            hud.Free();
            network.Free();
        }
    }

    [Test]
    public void FiringDemandTracksGroupAndModifierRevisionsAndLiveCooldown()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var (ship, left, right) = Fit(context, "laser_mk2", "laser_mk1");
        var equipment = ship.EquipmentController;
        var runtime = ship.ShipRuntime;
        equipment.ApplyWeaponGroupDefinition(["weapon_1", "weapon_2"], ["weapon_2"]);
        var input = new ShipInputState { FireMask = 1, WeaponRevision = equipment.Revision };
        double Demand() => ShipEnergyUsage.FiringDemand(runtime, equipment.EquipmentSnapshot, input);
        Assert.That(Demand(), Is.Zero);
        Assert.That(left.TryAccept(0, 6, true), Is.True);
        Assert.That(right.TryAccept(0, 6, true), Is.True);
        Assert.That(Demand(), Is.EqualTo(24));
        input = input with { FireMask = 2 };
        Assert.That(Demand(), Is.EqualTo(16));
        input = input with { FireMask = 3 };
        Assert.That(Demand(), Is.EqualTo(24));
        var source = new StatContributionSource(StatContributionKind.Player, 1);
        runtime.SetStatModifiers(source, [new(ShipStat.WeaponAttackSpeed, StatModifierOperation.Increased, .5)]);
        Assert.That(Demand(), Is.EqualTo(36));
        var slot = equipment.FindSlot("weapon_2");
        Assert.That(ship.ShipWeaponController.GetEffectiveValues(slot).AttackSpeed, Is.EqualTo(9));
        equipment.ApplyWeaponGroupDefinition(["weapon_1"], ["weapon_2"]);
        Assert.That(Demand(), Is.Zero);
        input = input with { WeaponRevision = equipment.Revision };
        Assert.That(ship.ShipWeaponController.GetEffectiveValues(slot).AttackSpeed, Is.EqualTo(12));
        Assert.That(Demand(), Is.EqualTo(42));
        runtime.RemoveStatModifiers(source);
        Assert.That(Demand(), Is.EqualTo(28));
        var disrupted = GameplayDefinitions.Current.Conditions.GetById("disrupted");
        runtime.SetCondition(disrupted, true);
        Assert.That(Demand(), Is.Zero);
        runtime.SetCondition(disrupted, false);
        Assert.That(Demand(), Is.EqualTo(28));
        runtime.Expire(10);
        Assert.That(Demand(), Is.Zero);
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void PairedLasersFireTogetherAtTheSlowerRateFromDistinctMuzzles(byte mask)
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var (ship, left, right) = Fit(context, "laser_mk2", "laser_mk1");
        var equipment = ship.EquipmentController;
        var first = (WeaponItemDefinition)equipment.EquipmentSnapshot.Slots[equipment.FindSlot("weapon_1")]!.ItemDefinition;
        var second = (WeaponItemDefinition)equipment.EquipmentSnapshot.Slots[equipment.FindSlot("weapon_2")]!.ItemDefinition;
        Assert.That(first.AttackSpeed, Is.Not.EqualTo(second.AttackSpeed));
        var rate = Math.Min(first.AttackSpeed, second.AttackSpeed);
        var interval = SimulationTiming.StepsPerSecond / rate;
        var volleyCost = ((EnergySupplyDefinition)first.Supply).EnergyPerShot + ((EnergySupplyDefinition)second.Supply).EnergyPerShot;
        equipment.ApplyWeaponGroupDefinition(["weapon_1", "weapon_2"], ["weapon_1", "weapon_2"]);
        ship.SetInput(new() { FireMask = mask, WeaponRevision = equipment.Revision });
        var energy = ship.ShipRuntime.Energy.Current;
        var shots = new List<AcceptedShot>();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var simulation = Simulation(context, abilities);
        simulation.Accepted = shots.Add;
        var publications = 0;
        ship.ShipRuntime.Changed += () =>
        {
            publications++;
            Assert.That(left.Sequence, Is.EqualTo(right.Sequence).And.EqualTo(publications));
        };
        for (var tick = 0; tick <= Math.Ceiling(2 * interval); tick++) simulation.Step(tick, _ => true);
        Assert.That(publications, Is.EqualTo(3));
        Assert.That(shots.Count, Is.EqualTo(6));
        for (var i = 0; i < shots.Count; i++)
        {
            Assert.That(shots[i].Tick, Is.EqualTo(Math.Ceiling(i / 2 * interval)));
            Assert.That(shots[i].Muzzle, Is.EqualTo(i % 2));
            Assert.That(shots[i].Origin, Is.EqualTo(ship.GlobalTransform * ship.ShipRuntime.WeaponFixturePoints[i % 2]));
        }
        Assert.That(ship.ShipRuntime.Energy.Current, Is.EqualTo(energy - 3 * volleyCost));
        Assert.That(ShipEnergyUsage.FiringDemand(ship.ShipRuntime, equipment.EquipmentSnapshot, ship.WeaponInput), Is.EqualTo(rate * volleyCost));
        var values = ship.ShipWeaponController.GetEffectiveValues(equipment.FindSlot("weapon_1"));
        var boosted = first.Damage * (1 + first.SetBonusPercent / 100);
        Assert.That(values.AttackSpeed, Is.EqualTo(rate));
        Assert.That(values.Damage, Is.EqualTo(boosted).Within(1e-8));
        Assert.That(values.SustainedDps, Is.EqualTo(boosted * rate).Within(1e-8));
    }

    [Test]
    public void SoloGroupKeepsItsOwnRateAndPairWaitsForOutstandingCooldown()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var (ship, left, right) = Fit(context, "laser_mk2", "prototype_laser_mk3");
        var equipment = ship.EquipmentController;
        equipment.ApplyWeaponGroupDefinition(["weapon_1", "weapon_2"], ["weapon_1"]);
        ship.SetInput(new() { FireMask = 2, WeaponRevision = equipment.Revision });
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var simulation = Simulation(context, abilities);
        simulation.Step(0, _ => true);
        Assert.That(left.NextEligibleTick, Is.EqualTo(10));
        Assert.That(right.Sequence, Is.Zero);
        Assert.That(ShipEnergyUsage.FiringDemand(ship.ShipRuntime, equipment.EquipmentSnapshot, ship.WeaponInput), Is.EqualTo(12));
        ship.SetInput(ship.ShipInputState with { FireMask = 1 });
        for (var tick = 1; tick <= 10; tick++) simulation.Step(tick, _ => true);
        Assert.That(left.Sequence, Is.EqualTo(2));
        Assert.That(right.Sequence, Is.EqualTo(1));
        Assert.That(left.LastAcceptedTick, Is.EqualTo(10));
        Assert.That(right.LastAcceptedTick, Is.EqualTo(10));
        Assert.That(left.NextEligibleTick, Is.EqualTo(25));
        Assert.That(right.NextEligibleTick, Is.EqualTo(25));
        equipment.ApplyWeaponGroupDefinition(["weapon_1"], ["weapon_2"]);
        var solo = ship.ShipWeaponController.GetEffectiveValues(equipment.FindSlot("weapon_1"));
        Assert.That(solo.AttackSpeed, Is.EqualTo(6));
        Assert.That(solo.Damage, Is.EqualTo(8));
    }

    [Test]
    public void SwitchingFromSoloToPairedFirePreservesFractionalCadence()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var (ship, left, right) = Fit(context, "laser_mk4", "laser_mk4");
        var equipment = ship.EquipmentController;
        equipment.ApplyWeaponGroupDefinition(["weapon_1", "weapon_2"], ["weapon_1"]);
        ship.SetInput(new() { FireMask = 2, WeaponRevision = equipment.Revision });
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var simulation = Simulation(context, abilities);
        simulation.Step(0, _ => true);
        ship.SetInput(ship.ShipInputState with { FireMask = 1 });
        for (var tick = 1; tick <= 23; tick++) simulation.Step(tick, _ => true);
        Assert.That(left.Sequence, Is.EqualTo(4));
        Assert.That(right.Sequence, Is.EqualTo(3));
        Assert.That(left.LastAcceptedTick, Is.EqualTo(23));
        Assert.That(left.NextEligibleTick, Is.EqualTo(right.NextEligibleTick));
    }

    [Test]
    public void InsufficientEnergyForBothWeaponsSpendsNothing()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var (ship, left, right) = Fit(context, "laser_mk1", "laser_mk2");
        Assert.That(ship.ShipRuntime.TrySpendEnergy(ship.ShipRuntime.Energy.Current - 3), Is.True);
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var simulation = Simulation(context, abilities);
        simulation.Step(0, _ => true);
        Assert.That(simulation.AcceptedCount, Is.Zero);
        Assert.That(left.Sequence, Is.Zero);
        Assert.That(right.Sequence, Is.Zero);
        Assert.That(ship.ShipRuntime.Energy.Current, Is.EqualTo(3));
    }

    [Test]
    public void ReloadBlocksBothGunsUntilTheLaterDeadline()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var (ship, left, right) = Fit(context, "vulcan_mk1", "vulcan_mk2");
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var simulation = Simulation(context, abilities);
        for (var tick = 0; tick <= 405; tick++)
        {
            simulation.MaintainReloads(tick);
            simulation.Step(tick, _ => true);
        }
        Assert.That(left.Sequence, Is.EqualTo(80));
        Assert.That(right.Sequence, Is.EqualTo(80));
        Assert.That(left.ReloadDeadlineTick, Is.EqualTo(406));
        Assert.That(right.IsReloading, Is.False);
        simulation.MaintainReloads(406);
        simulation.Step(406, _ => true);
        Assert.That(left.LastAcceptedTick, Is.EqualTo(406));
        Assert.That(right.LastAcceptedTick, Is.EqualTo(406));
        var second = ship.ShipWeaponController.GetEffectiveValues(ship.EquipmentController.FindSlot("weapon_2"));
        Assert.That(second.SustainedDps, Is.EqualTo(3.5 * 1.1 * 80 * 60 / 406).Within(1e-8));
    }

    [Test]
    public void UnequalMagazinesCountOverlappingReloadsOnlyOnce()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var (ship, left, right) = Fit(context, "vulcan_mk1", "vulcan_mk3");
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var simulation = Simulation(context, abilities);
        // The 80- and 90-round magazines empty together on the 720th volley.
        const int cycle = 720 * 4 + 9 * (90 - 4) + 7 * (69 - 4);
        for (var tick = 0; tick <= cycle; tick++)
        {
            simulation.MaintainReloads(tick);
            simulation.Step(tick, _ => true);
        }
        Assert.That(left.Sequence, Is.EqualTo(721));
        Assert.That(right.LastAcceptedTick, Is.EqualTo(cycle));
        var first = ship.ShipWeaponController.GetEffectiveValues(ship.EquipmentController.FindSlot("weapon_1"));
        Assert.That(first.SustainedDps, Is.EqualTo(2.8 * 1.1 * 720 * 60 / cycle).Within(1e-8));
    }

    [Test]
    public void RocketsReserveBothFlightsAndCarryBoostedDamage()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var (_, left, right) = Fit(context, "rocket_launcher_mk1", "rocket_launcher_mk2", true);
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var simulation = Simulation(context, abilities);
        var pool = context.GameWorld.Projectiles;
        pool.Restore(new ProjectileFlight[ProjectilePool.Capacity - 1], 0);
        simulation.Step(0, _ => true);
        Assert.That(pool.Count, Is.EqualTo(ProjectilePool.Capacity - 1));
        Assert.That(left.Rounds, Is.EqualTo(1));
        Assert.That(right.Rounds, Is.EqualTo(1));
        pool.Clear();
        simulation.Step(1, _ => true);
        Assert.That(pool.Count, Is.EqualTo(2));
        Assert.That(pool.Active[0].Damage.Damage, Is.EqualTo(132).Within(1e-8));
        Assert.That(pool.Active[1].Damage.Damage, Is.EqualTo(209).Within(1e-8));
        Assert.That(pool.Active[0].Origin, Is.Not.EqualTo(pool.Active[1].Origin));
        Assert.That(left.Rounds, Is.Zero);
        Assert.That(right.Rounds, Is.Zero);
    }

    private static WeaponSimulation Simulation(TestWorldContext context, AbilityRuntime abilities)
    {
        var session = Guid.NewGuid();
        return new(context.GameWorld, abilities) { Session = () => session, EntityIndex = _ => 1 };
    }

    private static (ShipController, WeaponRuntimeState, WeaponRuntimeState) Fit(TestWorldContext context,
        string first, string second, bool upgrade = false)
    {
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = world.Players[1].ControlledShip!;
        ship.GlobalPosition = new(10000, 10000);
        var equipment = ship.EquipmentController;
        var store = equipment.ItemStore;
        var container = equipment.ItemContainer;
        var firstSlot = equipment.FindSlot("weapon_1");
        var secondSlot = equipment.FindSlot("weapon_2");
        ItemFixture.MoveAway(store, container, firstSlot, secondSlot);
        if (upgrade) ItemFixture.Place(store, container, equipment.FindSlot("hightech_slot_1"), "heavy_weapon_upgrade");
        var left = ItemFixture.Place(store, container, firstSlot, first);
        var right = ItemFixture.Place(store, container, secondSlot, second);
        ship.ShipRuntime.CommitConfiguration(0);
        ship.SetInput(new() { FireMask = 1, WeaponRevision = equipment.Revision });
        return (ship, left.WeaponRuntimeState!, right.WeaponRuntimeState!);
    }
}
