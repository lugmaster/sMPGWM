using sMPGWM.Scripts.AbilitySystem;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class WeaponReloadRestorationTests
{
    [Test]
    public void PowerSwitchOnlyRemovesWeaponDrawAndRearmsAfterLongestEffectiveReload()
    {
        var world = CreateWorld(true);
        try
        {
            var ship = world.Players[1].ControlledShip!;
            FitHeavySecondary(ship);
            var runtime = ship.ShipRuntime;
            runtime.SetStatModifiers(new(StatContributionKind.Player, 1),
                [new(ShipStat.WeaponReloadDuration, StatModifierOperation.Increased, 1)]);
            runtime.SetTools(true, false, 3);
            var oldDemand = runtime.EnergyConsumption;
            var passive = 0d;
            var cooldown = GameConfig.WeaponReactivationCooldownTicks;
            foreach (var item in ship.EquipmentController.EquipmentSnapshot.Slots)
            {
                if (item?.ItemDefinition is not WeaponItemDefinition weapon) continue;
                passive += weapon.EnergyConsumption;
                cooldown = Math.Max(cooldown, runtime.ResolveWeaponValues(weapon).ReloadDurationTicks);
            }
            var magazine = Magazine(ship);
            Assert.That(magazine.TryAccept(0, 15, true), Is.True);
            Assert.That(magazine.TryStartReload(1), Is.True);
            Assert.That(runtime.TryToggleWeaponSystems(2), Is.True);
            Assert.That(runtime.WeaponsAvailable, Is.False);
            Assert.That(runtime.EnergyConsumption, Is.EqualTo(oldDemand - passive));
            Assert.That(runtime.MiningActive, Is.True);
            Assert.That(runtime.ToolEnergyConsumption, Is.EqualTo(3));
            Assert.That(runtime.AbilityAdmissionAvailable, Is.True);
            Assert.That(runtime.WeaponReactivationTick, Is.EqualTo(2 + cooldown));
            Assert.That(magazine.IsReloading, Is.False);
            runtime.MaintainReloads(1 + cooldown);
            Assert.That(magazine.Rounds, Is.EqualTo(magazine.Capacity - 1));
            Assert.That(runtime.TryToggleWeaponSystems(1 + cooldown), Is.False);
            Assert.That(runtime.TryToggleWeaponSystems(2 + cooldown), Is.True);
            Assert.That(runtime.EnergyConsumption, Is.EqualTo(oldDemand));
            Assert.That(runtime.WeaponReactivationTick, Is.Zero);
            Assert.That(runtime.WeaponsAvailable, Is.True);
            Assert.That(magazine.Rounds, Is.EqualTo(magazine.Capacity));
            Assert.That(magazine.Sequence, Is.EqualTo(1));
            Assert.That(magazine.CanAccept(2 + cooldown, 15), Is.True);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void WeaponInstalledWhilePoweredOffWaitsAFullReloadFromTheTransferTick()
    {
        var world = CreateWorld(true, new StartLoadout());
        try
        {
            var player = world.Players[1];
            var ship = player.ControlledShip!;
            var runtime = ship.ShipRuntime;
            Assert.That(runtime.TryToggleWeaponSystems(1), Is.True);
            var address = EquipmentTransitions.Remove(ship, "weapon_1");
            var inventory = ship.InventoryController;
            var item = inventory.InventorySnapshot.Slots[address]!;
            var reload = runtime.ResolveWeaponValues((WeaponItemDefinition)item.ItemDefinition).ReloadDurationTicks;
            var transferTick = runtime.WeaponReactivationTick;
            runtime.AdvanceResources(transferTick - 1);
            Assert.That(player.Transfer(new(0, ItemCellAddress.Inventory(address), item.Id,
                ItemCellAddress.Equipment("weapon_1"), null, inventory.Revision, ship.EquipmentController.Revision),
                transferTick), Is.EqualTo(TransferResult.Success));
            Assert.That(runtime.WeaponReactivationTick, Is.EqualTo(transferTick + reload));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void SwitchingOffBlocksNewFireButLetsExistingShellFinishItsFlight()
    {
        var world = CreateWorld(true);
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var session = Guid.NewGuid();
        using var weapons = new WeaponSimulation(world, abilities) { Session = () => session, EntityIndex = _ => 1 };
        try
        {
            var ship = world.Players[1].ControlledShip!;
            FitHeavySecondary(ship);
            ship.GlobalPosition = new(10000, 10000);
            ship.SetInput(new(Vector2.Zero, 0, false, false, false, false, 2, ship.EquipmentController.Revision));
            weapons.Step(0, _ => true);
            Assert.That(world.Projectiles.Count, Is.EqualTo(1));
            var flight = world.Projectiles.Active[0];
            Assert.That(ship.ShipRuntime.TryToggleWeaponSystems(1), Is.True);
            ship.SetInput(ship.ShipInputState with { FireMask = 3 });
            ProjectileEventKind? result = null;
            weapons.ProjectileChanged = value => result = value.Kind;
            weapons.Step(1, _ => true);
            Assert.That(world.Projectiles.Count, Is.EqualTo(1));
            weapons.Step((long)Math.Ceiling(flight.DurationTicks), _ => true);
            Assert.That(result, Is.EqualTo(ProjectileEventKind.Expire));
            Assert.That(world.Projectiles.Count, Is.Zero);
            Assert.That(weapons.AcceptedCount, Is.EqualTo(1));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void IdleReloadWaitsForTriggerReleaseAndUsesEffectiveDuration()
    {
        var world = CreateWorld(true);
        try
        {
            var ship = world.Players[1].ControlledShip!;
            var runtime = ship.ShipRuntime;
            runtime.SetStatModifiers(new(StatContributionKind.Player, 1),
                [new(ShipStat.WeaponReloadDuration, StatModifierOperation.Increased, .5)]);
            var magazine = Magazine(ship);
            var duration = ship.ShipWeaponController.GetEffectiveValues(ship.EquipmentController.FindSlot("weapon_1")).ReloadDurationTicks;
            Assert.That(magazine.TryAccept(0, 0.1, true), Is.True);
            var delay = GameConfig.WeaponIdleReloadDelayTicks;
            for (var tick = 1; tick <= delay; tick++)
            {
                runtime.MaintainReloads(tick);
                magazine.TryAccept(tick, 0.1, true);
            }
            runtime.MaintainReloads(delay * 2 - 1);
            Assert.That(magazine.IsReloading, Is.False);
            runtime.MaintainReloads(delay * 2);
            Assert.That(magazine.ReloadDeadlineTick, Is.EqualTo(delay * 2 + duration));
            runtime.MaintainReloads(delay * 2 + duration);
            Assert.That(magazine.Rounds, Is.EqualTo(magazine.Capacity));
            Assert.That(magazine.IsReloading, Is.False);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void RestoredShipRetainsPowerStateAttackPermissionsAndCooldown()
    {
        var source = CreateWorld(true);
        var target = CreateWorld(false);
        try
        {
            var runtime = source.Players[1].ControlledShip!.ShipRuntime;
            Assert.That(runtime.AttackPermissions, Is.EqualTo(TargetCategories.None));
            Assert.Throws<ArgumentOutOfRangeException>(() => runtime.SetAttackPermissions(TargetCategories.Enemy));
            runtime.SetAttackPermissions(TargetCategories.Neutral | TargetCategories.Allied);
            Assert.That(runtime.TryToggleWeaponSystems(0), Is.True);
            target.RestoreState(source.CaptureState(1, 0));
            var restored = target.Players[1].ControlledShip!.ShipRuntime;
            Assert.That(restored.WeaponSystemsEnabled, Is.False);
            Assert.That(restored.AttackPermissions, Is.EqualTo(runtime.AttackPermissions));
            Assert.That(restored.EnergyConsumption, Is.EqualTo(runtime.EnergyConsumption));
            Assert.That(restored.WeaponReactivationTick, Is.EqualTo(runtime.WeaponReactivationTick));
            Assert.That(restored.TryToggleWeaponSystems(restored.WeaponReactivationTick), Is.True);
            Assert.That(restored.EnergyConsumption, Is.GreaterThan(runtime.EnergyConsumption));
        }
        finally { target.Clear(); target.Free(); source.Clear(); source.Free(); }
    }

    [Test]
    public void RestoreKeepsTheFractionalDeadlineButStartsANewTriggerPress()
    {
        var source = CreateWorld(true);
        var target = CreateWorld(false);
        try
        {
            var live = Magazine(source.Players[1].ControlledShip!);
            Assert.That(live.TryAccept(0, 24, true), Is.True);
            Assert.That(live.TryAccept(1, 24, true), Is.False);
            Assert.That(live.TryAccept(2, 24, true), Is.False);
            target.RestoreState(source.CaptureState(2, 0));
            var restored = Magazine(target.Players[1].ControlledShip!);
            Assert.That(restored.SameAs(live), Is.True);
            Assert.That(restored.NextEligibleTick, Is.EqualTo(2.5));
            Assert.That(restored.CanAccept(2, 24), Is.False);

            Assert.That(live.TryAccept(3, 24, true), Is.True);
            Assert.That(restored.TryAccept(3, 24, true), Is.True);
            Assert.That(live.NextEligibleTick, Is.EqualTo(5));
            Assert.That(restored.NextEligibleTick, Is.EqualTo(5.5));
            Assert.That(restored.Sequence, Is.EqualTo(2));
            Assert.That(restored.Rounds, Is.EqualTo(restored.Capacity - 2));
        }
        finally { target.Clear(); target.Free(); source.Clear(); source.Free(); }
    }

    [Test]
    public void RestoreDiscardsTheTimingCorrectionFromAnAlreadyCompletedReload()
    {
        var source = CreateWorld(true);
        var target = CreateWorld(false);
        try
        {
            var live = Magazine(source.Players[1].ControlledShip!);
            Assert.That(live.TryAccept(0, 8, true), Is.True);
            Assert.That(live.TryStartReload(1, 4), Is.True);
            Assert.That(live.CompleteReload(5), Is.True);
            target.RestoreState(source.CaptureState(5, 0));
            var restored = Magazine(target.Players[1].ControlledShip!);
            Assert.That(restored.IsReloading, Is.False);
            Assert.That(restored.Rounds, Is.EqualTo(restored.Capacity));
            Assert.That(restored.NextEligibleTick, Is.EqualTo(7.5));

            // The old four-tick reload would restart the phase at the new 2.5-tick interval.
            Assert.That(live.TryAccept(7, 24, true), Is.False);
            Assert.That(restored.TryAccept(7, 24, true), Is.False);
            Assert.That(live.TryAccept(8, 24, true), Is.True);
            Assert.That(restored.TryAccept(8, 24, true), Is.True);
            Assert.That(live.NextEligibleTick, Is.EqualTo(10.5));
            Assert.That(restored.NextEligibleTick, Is.EqualTo(10));
        }
        finally { target.Clear(); target.Free(); source.Clear(); source.Free(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void WorldRestoreRebuildsUpgradesAndRetainsSupplyAndCooldown(bool equipped)
    {
        var source = CreateWorld(true, new StartLoadout());
        var target = CreateWorld(false);
        try
        {
            var data = GameplayDefinitions.Current;
            var ship = source.Players[1].ControlledShip!;
            var store = source.ItemStore;
            var cargo = ship.InventoryController.ItemContainer;
            Assert.That(store.CreateItems(cargo, "vulcan_mk3", 1), Is.EqualTo(InventoryResult.Success));
            Assert.That(store.CreateItems(cargo, "pale_cyan_shard", 1, "fractured"), Is.EqualTo(InventoryResult.Success));
            Assert.That(store.CreateItems(cargo, "red_stardust", 1, "impure"), Is.EqualTo(InventoryResult.Success));
            var id = cargo.Entities[0]!.Id;
            var shard = cargo.Entities[1]!.Id;
            var dust = cargo.Entities[2]!.Id;
            Assert.That(store.TryUpgrade(cargo, id, [shard, dust],
                [data.Modifiers.GetIndexById("ammo_capacity_flat"), data.Modifiers.GetIndexById("weapon_damage_increased")],
                data.SpaceStations.GetById("armory_station")), Is.True);
            if (equipped)
            {
                EquipmentTransitions.Remove(ship, "weapon_1");
                EquipmentTransitions.Install(ship, "weapon_1", 0);
                ship.ShipRuntime.CommitConfiguration(1);
            }
            var original = store.GetItem(id);
            var definition = (WeaponItemDefinition)original.ItemDefinition;
            Assert.That(original.WeaponRuntimeState!.TryAccept(2, definition.AttackSpeed, true), Is.True);
            target.RestoreState(source.CaptureState(2, 0));
            var restored = target.ItemStore.GetItem(id);
            Assert.That(target.ItemStore.GetLocation(id), Is.EqualTo(store.GetLocation(id)));
            Assert.That(restored.BaseDefinition, Is.SameAs(data.Items.GetById("vulcan_mk3")));
            Assert.That(restored.Upgrades, Is.EqualTo(original.Upgrades));
            Assert.That(restored.ItemDefinition, Is.EqualTo(definition).And.Not.SameAs(definition));
            Assert.That(restored.WeaponExecutionPlan!.Definition, Is.SameAs(restored.ItemDefinition));
            Assert.That(restored.WeaponRuntimeState, Is.Not.SameAs(original.WeaponRuntimeState));
            Assert.That(restored.WeaponRuntimeState!.Capacity, Is.EqualTo(original.WeaponRuntimeState.Capacity));
            Assert.That(restored.WeaponRuntimeState.SameAs(original.WeaponRuntimeState), Is.True);
            var restoredCargo = target.Players[1].ControlledShip!.InventoryController.ItemContainer;
            Assert.That(restoredCargo.Slots, Does.Not.Contain(shard).And.Not.Contain(dust));
        }
        finally { target.Clear(); target.Free(); source.Clear(); source.Free(); }
    }

    [Test]
    public void RestoredReloadKeepsOriginalDeadlineAndCompletesWithoutReadyOwner()
    {
        var source = CreateWorld(true);
        var target = CreateWorld(false);
        try
        {
            var original = source.Players[1].ControlledShip!;
            var state = Magazine(original);
            Assert.That(original.ShipRuntime.WeaponsAvailable, Is.True);
            Assert.That(state.TryAccept(0, 15, true), Is.True);
            Assert.That(state.TryStartReload(10), Is.True);
            var saved = source.CaptureState(50, 0);
            target.RestoreState(saved);
            var ship = target.Players[1].ControlledShip!;
            var restored = Magazine(ship);
            Assert.That(restored.Rounds, Is.EqualTo(state.Capacity - 1));
            Assert.That(restored.ReloadStartTick, Is.EqualTo(10));
            var deadline = 10 + state.ReloadDurationTicks;
            Assert.That(restored.ReloadDeadlineTick, Is.EqualTo(deadline));
            Assert.That(restored.Revision, Is.EqualTo(state.Revision));
            using var simulationAbilities = new AbilityRuntime(GameplayDefinitions.Current);
            using var simulation = new WeaponSimulation(target, simulationAbilities);
            simulation.MaintainReloads(deadline - 1);
            Assert.That(restored.IsReloading, Is.True);
            target.Players[1].AssignShip(null);
            simulation.MaintainReloads(deadline);
            Assert.That(restored.Rounds, Is.EqualTo(state.Capacity));
            Assert.That(restored.IsReloading, Is.False);
            Assert.That(restored.Sequence, Is.EqualTo(1));
            Assert.That(state.IsReloading, Is.True);
        }
        finally { target.Clear(); target.Free(); source.Clear(); source.Free(); }
    }

    [TestCase("reactor")]
    [TestCase("weapon_1")]
    public void RemovingRequiredEquipmentOnDeadlineCancelsWithoutFilling(string component)
    {
        var world = CreateWorld(true);
        try
        {
            var ship = world.Players[1].ControlledShip!;
            var state = Magazine(ship);
            Assert.That(state.TryAccept(0, 15, true), Is.True);
            Assert.That(state.TryStartReload(1), Is.True);
            var deadline = 1 + state.ReloadDurationTicks;
            Assert.That(state.ReloadDeadlineTick, Is.EqualTo(deadline));
            using var simulationAbilities = new AbilityRuntime(GameplayDefinitions.Current);
            using var simulation = new WeaponSimulation(world, simulationAbilities);
            var removed = EquipmentTransitions.Remove(ship, component);
            var battery = component == "reactor" ? EquipmentTransitions.Remove(ship, "battery") : -1;
            ship.ShipRuntime.CommitConfiguration(deadline);
            simulation.MaintainReloads(deadline);
            Assert.That(state.IsReloading, Is.False);
            Assert.That(state.Rounds, Is.EqualTo(state.Capacity - 1));
            EquipmentTransitions.Install(ship, component, removed);
            if (battery >= 0) EquipmentTransitions.Install(ship, "battery", battery);
            ship.ShipRuntime.CommitConfiguration(deadline + 1);
            simulation.MaintainReloads(deadline + 1);
            Assert.That(state.Rounds, Is.EqualTo(state.Capacity - 1));
            Assert.That(state.IsReloading, Is.False);
        }
        finally { world.Clear(); world.Free(); }
    }

    [TestCase("modifier")]
    [TestCase("afterburner")]
    [TestCase("resources")]
    [TestCase("expiry")]
    [TestCase("health")]
    [TestCase("damage")]
    public void ReloadCancellationOverflowRejectsCoordinationBeforeAnyMutation(string operation)
    {
        var world = CreateWorld(true);
        try
        {
            var ship = world.Players[1].ControlledShip!;
            var runtime = ship.ShipRuntime;
            var weapon = Magazine(ship);
            Assert.That(weapon.TryAccept(0, 15, true), Is.True);
            Assert.That(weapon.TryStartReload(1), Is.True);
            weapon.Restore(long.MaxValue - 1, weapon.NextEligibleTick, weapon.Sequence, weapon.LastAcceptedTick,
                weapon.Rounds, weapon.ReloadStartTick, weapon.ReloadDeadlineTick);
            var before = runtime.CaptureState();
            var stats = runtime.ResolvedShipStats;
            var notifications = 0;
            runtime.Changed += () => notifications++;
            Assert.Throws<OverflowException>(() =>
            {
                switch (operation)
                {
                    case "modifier": runtime.SetStatModifiers(new(sMPGWM.Scripts.StatSystem.StatContributionKind.Player, 1),
                        [new(sMPGWM.Scripts.StatSystem.ShipStat.EnergyProduction, sMPGWM.Scripts.StatSystem.StatModifierOperation.More, -1)]); break;
                    case "afterburner": runtime.SetAfterburner(true); break;
                    case "resources": runtime.AdvanceResources(runtime.AuthoritativeTick + 1); break;
                    case "expiry": runtime.Expire(runtime.AuthoritativeTick + 1); break;
                    case "health": runtime.SetHealthCurrent(0); break;
                    case "damage": runtime.ResolveDamage(double.MaxValue); break;
                }
            });
            var after = runtime.CaptureState();
            Assert.That(after.Revision, Is.EqualTo(before.Revision));
            Assert.That(after.ConfigurationRevision, Is.EqualTo(before.ConfigurationRevision));
            Assert.That(after.AuthoritativeTick, Is.EqualTo(before.AuthoritativeTick));
            Assert.That(after.LastResourceTick, Is.EqualTo(before.LastResourceTick));
            Assert.That(after.HealthCurrent, Is.EqualTo(before.HealthCurrent));
            Assert.That(after.EnergyCurrent, Is.EqualTo(before.EnergyCurrent));
            Assert.That(after.ShieldCurrent, Is.EqualTo(before.ShieldCurrent));
            Assert.That(after.AfterburnerActive, Is.EqualTo(before.AfterburnerActive));
            Assert.That(runtime.ResolvedShipStats, Is.EqualTo(stats));
            Assert.That(runtime.Conditions, Does.Not.Contain("dead"));
            Assert.That(weapon.IsReloading, Is.True);
            Assert.That(weapon.Revision, Is.EqualTo(long.MaxValue - 1));
            Assert.That(notifications, Is.Zero);
            weapon.Restore(4, weapon.NextEligibleTick, weapon.Sequence, weapon.LastAcceptedTick,
                weapon.Rounds, weapon.ReloadStartTick, weapon.ReloadDeadlineTick);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void InventoryReloadIsRejectedBeforeInstallingWorld()
    {
        var source = CreateWorld(true);
        var target = CreateWorld(false);
        try
        {
            var player = source.Players[1];
            Assert.That(source.ItemStore.CreateItems(player.InventoryController!.ItemContainer, "vulcan_mk1", 1), Is.EqualTo(InventoryResult.Success));
            var saved = source.CaptureState(50, 0);
            WeaponRuntimeState? invalid = null;
            foreach (var item in saved.Ships[0].Inventory!.Slots)
                if (item?.DefinitionId == "vulcan_mk1") { invalid = item.WeaponRuntimeState; break; }
            Assert.That(invalid, Is.Not.Null);
            invalid!.TryAccept(0, 15, true);
            invalid.TryStartReload(10);
            Assert.Throws<ArgumentException>(() => target.RestoreState(saved));
            Assert.That(target.Entities, Is.Empty);
        }
        finally { target.Clear(); target.Free(); source.Clear(); source.Free(); }
    }

    private static WeaponRuntimeState Magazine(ShipController ship) =>
        ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("weapon_1")]!.WeaponRuntimeState!;

    private static void FitHeavySecondary(ShipController ship)
    {
        var equipment = ship.EquipmentController;
        ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, equipment.FindSlot("hightech_slot_1"), "heavy_weapon_upgrade");
        ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, equipment.FindSlot("weapon_2"), "hercules_mk1");
        equipment.ApplyWeaponGroupDefinition(["weapon_1"], ["weapon_2"]);
        ship.ShipRuntime.CommitConfiguration(0);
    }

    private static GameWorld CreateWorld(bool spawn, ILoadout? loadout = null)
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = loadout ?? new StartLoadout() };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        if (spawn) world.ApproveSpawn(1, PlayerStartupData.Create());
        return world;
    }
}
