using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class WeaponReloadRestorationTests
{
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
            using var simulation = new WeaponSimulation(target);
            simulation.MaintainReloads(deadline - 1, _ => false);
            Assert.That(restored.IsReloading, Is.True);
            target.Players[1].AssignShip(null);
            simulation.MaintainReloads(deadline, _ => false);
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
            state.TryAccept(0, 15, true);
            state.TryStartReload(1);
            var deadline = 1 + state.ReloadDurationTicks;
            Assert.That(state.ReloadDeadlineTick, Is.EqualTo(deadline));
            using var simulation = new WeaponSimulation(world);
            var removed = EquipmentTransitions.Remove(ship, component);
            var battery = component == "reactor" ? EquipmentTransitions.Remove(ship, "battery") : -1;
            ship.ShipRuntime.CommitConfiguration(deadline);
            simulation.MaintainReloads(deadline, _ => false);
            Assert.That(state.IsReloading, Is.False);
            Assert.That(state.Rounds, Is.EqualTo(state.Capacity - 1));
            EquipmentTransitions.Install(ship, component, removed);
            if (battery >= 0) EquipmentTransitions.Install(ship, "battery", battery);
            ship.ShipRuntime.CommitConfiguration(deadline + 1);
            simulation.MaintainReloads(deadline + 1, _ => true);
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
            weapon.TryAccept(0, 15, true);
            weapon.TryStartReload(1);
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

    private static GameWorld CreateWorld(bool spawn)
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new DevelopmentLoadout() };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        if (spawn) world.ApproveSpawn(1, PlayerStartupData.Create());
        return world;
    }
}
