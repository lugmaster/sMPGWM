using sMPGWM.Scripts.GameplayDataSystem;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Tests.ShipSystem;

[Category("Godot")]
public sealed class PlayerRespawnTests
{
    private static GameWorld CreateWorld()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        world.ApproveSpawn(1, new("fighter"));
        return world;
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FirstShotAfterRespawnFiresAndReachesNetworkAndEffects(bool automatic)
    {
        var world = CreateWorld();
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        var effects = new ShotPresentationController();
        world.AddChild(effects);
        effects.Initialize(VfxAssetProvider.Current);
        var session = Guid.NewGuid();
        effects.Clear(-1, session);
        var networkWindow = new sMPGWM.Scripts.NetworkSystem.ShotSequenceWindow();
        networkWindow.Clear(session, -1);
        var shots = new List<AcceptedShot>();
        weapons.Session = () => session;
        weapons.EntityIndex = _ => (int)world.Players[1].ControlGeneration;
        weapons.Accepted = shots.Add;
        try
        {
            var owner = world.Players[1];
            var ship = owner.ControlledShip!;
            ship.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, ship.EquipmentController.Revision));
            weapons.Step(10, _ => true);
            Assert.That(shots.Count, Is.EqualTo(1));
            var previous = shots[0];
            Assert.That(networkWindow.Accept(session, previous.Item, previous.Sequence, 10, 10), Is.True);
            effects.Enqueue(previous, ship, true);
            Assert.That(effects.PendingCount, Is.EqualTo(1));
            effects.Advance(10);

            ship.ShipRuntime.SetHealthCurrent(0);
            world.StepPlayerRespawns(10, _ => true);
            var respawnTick = automatic ? owner.RespawnDeadlineTick : 11;
            if (!automatic) Assert.That(world.RequestRespawn(1, ship.EntityId, owner.ControlGeneration), Is.True);
            world.StepPlayerRespawns(respawnTick, _ => true);
            ship.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, ship.EquipmentController.Revision));
            var tick = respawnTick + 1;
            weapons.Step(tick, _ => true);
            Assert.That(shots.Count, Is.EqualTo(2), "The weapon must fire immediately after respawn.");
            var next = shots[1];
            var weapon = ship.EquipmentController.ItemContainer.Entities[ship.EquipmentController.FindSlot("weapon_1")]!.WeaponRuntimeState!;
            Assert.That(weapon.Rounds, Is.EqualTo(weapon.Capacity - 1));
            effects.Advance(tick);
            effects.Enqueue(next, ship, true);
            Assert.Multiple(() =>
            {
                Assert.That(networkWindow.Accept(session, next.Item, next.Sequence, tick, tick), Is.True,
                    "A new shot must not collide with the previous life's network history.");
                Assert.That(effects.PendingCount, Is.EqualTo(1),
                    "Respawned weapons must still produce effects and sound.");
                Assert.That(next.Sequence, Is.GreaterThan(previous.Sequence));
            });
            effects.Enqueue(next, ship, true);
            Assert.That(effects.PendingCount, Is.EqualTo(1), "Real duplicates must still be rejected.");
        }
        finally { world.Free(); }
    }

    [Test]
    public void ManualRespawnResetsCombatStatePreservesItemsAndRejectsPreviousLifeRequests()
    {
        var world = CreateWorld();
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var simulation = new GameplaySimulation(world, abilities);
        try
        {
            var owner = world.Players[1];
            var ship = owner.ControlledShip!;
            var entity = ship.EntityId;
            var generation = owner.ControlGeneration;
            var inventory = ship.InventoryController;
            var equipment = ship.EquipmentController;
            var origin = ship.GlobalPosition;
            var weapon = equipment.ItemContainer.Entities[equipment.FindSlot("weapon_1")]!;
            var state = weapon.WeaponRuntimeState!;
            Assert.That(state.TryAccept(0, 15, true), Is.True);
            Assert.That(state.TryStartReload(1), Is.True);
            Assert.That(abilities.Cast("shieldCapacityBoost", new(ship.ShipRuntime, ship.ShipRuntime, 0), 1), Is.EqualTo(AbilityActivationResult.Accepted));
            ship.Teleport(new(2000, 3000), 2, new(100, 200));
            ship.ShipRuntime.SetHealthCurrent(0);
            ship.SetInput(new(Vector2.Right, 2, true, true, false, false, 3, equipment.Revision));
            ship.Simulate(1d / 60);
            Assert.That(ship.Velocity, Is.EqualTo(Vector2.Zero));
            Assert.That(ship.MovementEnabled, Is.False);
            Assert.That(abilities.Cast("shieldCapacityBoost", new(ship.ShipRuntime, ship.ShipRuntime, 0), 2), Is.EqualTo(AbilityActivationResult.CasterIsDead));
            Assert.That(world.RequestRespawn(1, entity, generation + 1), Is.False);
            Assert.That(world.RequestRespawn(2, entity, generation), Is.False);
            Assert.That(world.RequestRespawn(1, entity, generation), Is.True);
            Assert.That(world.RequestRespawn(1, entity, generation), Is.True);
            simulation.Step(2, _ => true, (_, _, _) => { });

            Assert.That(owner.ControlledShip, Is.SameAs(ship));
            Assert.That(ship.EntityId, Is.Not.EqualTo(entity));
            Assert.That(owner.ControlGeneration, Is.EqualTo(generation + 1));
            Assert.That(ship.InventoryController, Is.SameAs(inventory));
            Assert.That(ship.EquipmentController, Is.SameAs(equipment));
            Assert.That(equipment.ItemContainer.Entities[equipment.FindSlot("weapon_1")], Is.SameAs(weapon));
            Assert.That(ship.GlobalPosition, Is.EqualTo(origin));
            Assert.That(ship.GlobalRotation, Is.Zero);
            Assert.That(ship.ShipRuntime.Health.Current, Is.EqualTo(ship.ShipRuntime.Health.Capacity));
            Assert.That(ship.ShipRuntime.Shield.Current, Is.EqualTo(ship.ShipRuntime.Shield.Capacity));
            Assert.That(ship.ShipRuntime.Energy.Current, Is.EqualTo(ship.ShipRuntime.Energy.Capacity));
            Assert.That(ship.ShipRuntime.ActiveBehaviours, Is.Empty);
            Assert.That(ship.ShipRuntime.Conditions, Does.Not.Contain("dead"));
            Assert.That(ship.ShipRuntime.AfterburnerActive, Is.False);
            Assert.That(ship.ShipInputState.FireMask, Is.Zero);
            Assert.That(state.Rounds, Is.EqualTo(state.Capacity));
            Assert.That(state.IsReloading, Is.False);
            Assert.That(state.CanAccept(2, 15), Is.True);
            Assert.That(state.Sequence, Is.EqualTo(1));
            Assert.That(ship.ShipRuntime.IsAlive, Is.True);
            Assert.That(world.RequestRespawn(1, ship.EntityId, owner.ControlGeneration), Is.False);
            ship.ShipRuntime.SetHealthCurrent(0);
            Assert.That(world.RequestRespawn(1, entity, generation), Is.False);
        }
        finally { world.Free(); }
    }

    [Test]
    public void ConfiguredTimerSurvivesRestorationAndUsesOriginalStartupPosition()
    {
        var previous = ConfigLoader.Instance.GetValue("general", "respawn_interval");
        var world = CreateWorld();
        var restored = new GameWorld { AuthoritativeItems = true };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(restored);
        try
        {
            ConfigLoader.Instance.SetValue("general", "respawn_interval", 2500);
            GameConfig.Load();
            var owner = world.Players[1];
            var origin = owner.ControlledShip!.GlobalPosition;
            owner.ControlledShip.Teleport(new(3000, 1000), 1, Vector2.Zero);
            owner.ControlledShip.ShipRuntime.SetHealthCurrent(0);
            world.StepPlayerRespawns(10, _ => true);
            Assert.That(owner.RespawnDeadlineTick, Is.EqualTo(160));
            world.StepPlayerRespawns(100, _ => true);
            restored.RestoreState(world.CaptureState(100, 0));
            var restoredOwner = restored.Players[1];
            restored.StepPlayerRespawns(159, _ => true);
            Assert.That(restoredOwner.ControlledShip!.ShipRuntime.IsAlive, Is.False);
            restored.StepPlayerRespawns(160, _ => true);
            Assert.That(restoredOwner.ControlledShip.ShipRuntime.IsAlive, Is.True);
            Assert.That(restoredOwner.ControlledShip.GlobalPosition, Is.EqualTo(origin));
            Assert.That(restoredOwner.RespawnDeadlineTick, Is.EqualTo(-1));
        }
        finally
        {
            ConfigLoader.Instance.SetValue("general", "respawn_interval", previous);
            GameConfig.Load();
            restored.Free();
            world.Free();
        }
    }

    [Test]
    public void ReplicasReceiveNewLifeAndReloadedItemsWithoutRevivingAnOldEntity()
    {
        var host = CreateWorld();
        var client = new GameWorld();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(client);
        try
        {
            var owner = host.Players[1];
            var ship = owner.ControlledShip!;
            var weapon = ship.EquipmentController.ItemContainer.Entities[ship.EquipmentController.FindSlot("weapon_1")]!;
            weapon.WeaponRuntimeState!.TryAccept(0, 15, true);
            client.ApplyTopology(host.CaptureTopology());
            using (var items = ItemSnapshotCodec.Encode(owner))
                Assert.That(ItemSnapshotCodec.Apply(items, client.Players[1]), Is.True);
            ship.ShipRuntime.SetHealthCurrent(0);
            var state = new ShipGameplaySyncState();
            ship.CaptureGameplaySyncState(state);
            var wreck = client.Players[1].ControlledShip!;
            Assert.That(wreck.ApplyGameplaySyncState(state), Is.True);
            Assert.That(wreck.ShipRuntime.IsAlive, Is.False);
            host.RequestRespawn(1, ship.EntityId, owner.ControlGeneration);
            host.StepPlayerRespawns(2, _ => true);
            client.ApplyTopology(host.CaptureTopology());
            var replica = client.Players[1].ControlledShip!;
            Assert.That(replica, Is.Not.SameAs(wreck));
            using (var items = ItemSnapshotCodec.Encode(owner))
                Assert.That(ItemSnapshotCodec.Apply(items, client.Players[1]), Is.True);
            ship.CaptureGameplaySyncState(state);
            Assert.That(replica.ValidateGameplaySyncState(state), Is.True);
            Assert.That(replica.ApplyGameplaySyncState(state), Is.True);
            Assert.That(replica.ShipRuntime.IsAlive, Is.True);
            Assert.That(replica.ShipRuntime.Health, Is.EqualTo(ship.ShipRuntime.Health));
            Assert.That(replica.ShipRuntime.Shield, Is.EqualTo(ship.ShipRuntime.Shield));
            Assert.That(replica.ShipRuntime.Energy.Current, Is.EqualTo(replica.ShipRuntime.Energy.Capacity));
            var replicaWeapon = replica.EquipmentController.EquipmentSnapshot.Slots[replica.EquipmentController.FindSlot("weapon_1")]!.WeaponRuntimeState!;
            Assert.That(replicaWeapon.Rounds, Is.EqualTo(replicaWeapon.Capacity));
            Assert.That(replicaWeapon.CanAccept(2, 15), Is.True);
            Assert.That(replicaWeapon.Sequence, Is.EqualTo(weapon.WeaponRuntimeState.Sequence));
        }
        finally { client.Free(); host.Free(); }
    }
}
