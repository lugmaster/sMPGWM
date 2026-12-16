using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Tests.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class RestoredWorldTests
{
    [Test]
    public void RestoreKeepsMovementPreferencesAndVelocityButDropsHeldControlsAndPresentation()
    {
        var source = CreateSource(out var abilities);
        var target = new GameWorld { AuthoritativeItems = true };
        try
        {
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(target);
            var ship = source.Players[2].ControlledShip!;
            var held = new ShipInputState(Vector2.Right, .5f, true, true, true, true, 3, ship.EquipmentController.Revision)
                { ActiveFixture = FixtureKind.Tools };
            ship.SetInput(held);
            ship.RestoreMovementMetadata(ship.DiscontinuityRevision, 5);
            ship.PresentedMovementFlags = 3;
            var saved = source.CaptureState(120, abilities.CaptureSequence());
            Assert.That(ship.ShipInputState, Is.EqualTo(held));
            Assert.That(ship.AppliedMovementFlags, Is.EqualTo(5));
            Assert.That(ship.PresentedMovementFlags, Is.EqualTo(3));

            var neutral = new ShipInputState { AutomaticBraking = true, ActiveFixture = FixtureKind.Tools };
            var published = false;
            target.EntitySpawned += restored =>
            {
                if (restored.EntityId != ship.EntityId) return;
                Assert.That(restored.ShipInputState, Is.EqualTo(neutral));
                Assert.That(restored.AppliedMovementFlags, Is.Zero);
                Assert.That(restored.PresentedMovementFlags, Is.Zero);
                Assert.That(restored.Velocity, Is.EqualTo(ship.Velocity));
                published = true;
            };
            target.RestoreState(saved);
            Assert.That(published, Is.True);
            var resumed = target.Players[2].ControlledShip!;
            Assert.That(resumed.ShipInputState, Is.EqualTo(neutral));

            var live = MovementStateAdapter.Capture(2, source.Players[2], 120);
            MovementStateAdapter.Restore(resumed, live);
            Assert.That(resumed.ShipInputState, Is.EqualTo(held));
            Assert.That(resumed.AppliedMovementFlags, Is.EqualTo(5));
        }
        finally
        {
            abilities.Dispose();
            target.Clear(); target.Free();
            source.Clear(); source.Free();
        }
    }

    [Test]
    public void CapturedWorldRestoresOwnersItemsResourcesEffectsAndContinuityWithoutDefaults()
    {
        var source = CreateSource(out var abilities);
        var target = new GameWorld { AuthoritativeItems = true, Loadout = new CallbackLoadout((_, _) => Assert.Fail("Restore applied starter defaults")) };
        try
        {
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(target);
            var saved = source.CaptureState(120, abilities.CaptureSequence());
            var published = 0;
            target.EntitySpawned += _ =>
            {
                Assert.That(target.Players.Count, Is.EqualTo(2));
                Assert.That(target.Entities.Count, Is.EqualTo(3));
                Assert.That(target.Entities[saved.Ships[1].Entity.EntityId].ShipRuntime.Shield.Current, Is.EqualTo(saved.Ships[1].Runtime.ShieldCurrent));
                published++;
            };
            target.RestoreState(saved);
            Assert.That(target.InitialCompletedTick, Is.EqualTo(120));
            Assert.That(target.Players.Count, Is.EqualTo(2));
            Assert.That(target.Entities.Count, Is.EqualTo(3));
            foreach (var player in saved.Players)
            {
                var restored = target.Players[player.Binding.Peer];
                Assert.That(restored.ControlGeneration, Is.EqualTo(player.Binding.Generation));
                Assert.That(restored.ControlledShip?.EntityId ?? "", Is.EqualTo(player.Binding.Entity));
            }
            foreach (var ship in saved.Ships)
            {
                var restored = target.Entities[ship.Entity.EntityId];
                Assert.That(restored.ShipRuntime.WeaponFixturePoints, Is.SameAs(restored.Definition.Presentation.WeaponFixturePoints));
                Assert.That(restored.ShipRuntime.WeaponFixturePoints, Is.EqualTo(source.Entities[ship.Entity.EntityId].ShipRuntime.WeaponFixturePoints));
                Assert.That(restored.GlobalPosition, Is.EqualTo(ship.Entity.Position));
                Assert.That(restored.GlobalRotation, Is.EqualTo(ship.Entity.Rotation));
                Assert.That(restored.Velocity, Is.EqualTo(ship.Entity.Velocity));
                Assert.That(restored.CaptureMovementState(), Is.EqualTo(ship.Movement));
                AssertContainer(target.ItemStore, restored.InventoryController!.ItemContainer, ship.Inventory!);
                AssertContainer(target.ItemStore, restored.EquipmentController.ItemContainer, ship.Equipment!);
                var runtime = restored.ShipRuntime.CaptureState();
                Assert.That(runtime.BaseStats, Is.EqualTo(ship.Runtime.BaseStats));
                Assert.That(runtime.ShieldCurrent, Is.EqualTo(ship.Runtime.ShieldCurrent));
                Assert.That(runtime.EnergyCurrent, Is.EqualTo(ship.Runtime.EnergyCurrent));
                Assert.That(runtime.Configuration.BatteryIdentity, Is.EqualTo(ship.Runtime.Configuration.BatteryIdentity));
                Assert.That(runtime.AuthoritativeTick, Is.EqualTo(ship.Runtime.AuthoritativeTick));
                Assert.That(runtime.LastResourceTick, Is.EqualTo(ship.Runtime.LastResourceTick));
                Assert.That(runtime.ShieldDowntimeDeadline, Is.EqualTo(ship.Runtime.ShieldDowntimeDeadline));
                Assert.That(runtime.Revision, Is.EqualTo(ship.Runtime.Revision));
                Assert.That(runtime.ConfigurationRevision, Is.EqualTo(ship.Runtime.ConfigurationRevision));
                Assert.That(runtime.FactionId, Is.EqualTo(ship.Runtime.FactionId));
                Assert.That(runtime.Behaviours, Is.EqualTo(ship.Runtime.Behaviours));
                Assert.That(runtime.Conditions, Is.EqualTo(ship.Runtime.Conditions));
                Assert.That(runtime.Grants.Count, Is.EqualTo(ship.Runtime.Grants.Count));
                restored.ShipRuntime.InitializeResources();
                Assert.That(restored.ShipRuntime.Shield.Current, Is.EqualTo(ship.Runtime.ShieldCurrent));
                Assert.That(restored.ShipRuntime.Energy.Current, Is.EqualTo(ship.Runtime.EnergyCurrent));
            }
            var activeShip = target.Players[2].ControlledShip!;
            Assert.That(activeShip.ShipRuntime.ActiveBehaviours.Count, Is.EqualTo(1));
            Assert.That(activeShip.ShipRuntime.Shield.Current, Is.EqualTo(37));
            Assert.That(activeShip.ShipRuntime.Energy.Current, Is.GreaterThan(0));
            var inventorySnapshot = target.Players[2].InventoryController!.InventorySnapshot;
            var equipmentSnapshot = activeShip.EquipmentController.EquipmentSnapshot;
            target.RestoreState(saved);
            Assert.That(published, Is.EqualTo(3));
            Assert.That(target.Players[2].InventoryController!.InventorySnapshot, Is.SameAs(inventorySnapshot));
            Assert.That(activeShip.EquipmentController.EquipmentSnapshot, Is.SameAs(equipmentSnapshot));
            Assert.That(activeShip.ShipRuntime.ActiveBehaviours.Count, Is.EqualTo(1));
            var recaptured = target.CaptureState(120, saved.AbilitySequence);
            Assert.That(recaptured.NextSpawnIndex, Is.EqualTo(saved.NextSpawnIndex));
            Assert.That(recaptured.AbilitySequence, Is.EqualTo(saved.AbilitySequence));
            Assert.That(source.Entities.Count, Is.EqualTo(3));
            Assert.That(source.Players[2].ControlledShip!.ShipRuntime.Shield.Current, Is.EqualTo(37));
        }
        finally
        {
            abilities.Dispose();
            target.Clear(); target.Free();
            source.Clear(); source.Free();
        }
    }

    [TestCase("runtime")]
    [TestCase("items")]
    [TestCase("movement")]
    [TestCase("fixture")]
    [TestCase("topology")]
    [TestCase("expired")]
    [TestCase("sequence")]
    [TestCase("selection")]
    public void MalformedWorldDoesNotPublishOrChangeSourceAndCanRetry(string invalid)
    {
        var source = CreateSource(out var abilities);
        var target = new GameWorld { AuthoritativeItems = true, Loadout = new CallbackLoadout((_, _) => Assert.Fail("Restore applied defaults")) };
        try
        {
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(target);
            var valid = source.CaptureState(120, abilities.CaptureSequence());
            var ships = new RestoredShipState[valid.Ships.Count];
            var players = new RestoredPlayerState[valid.Players.Count];
            for (var i = 0; i < ships.Length; i++) ships[i] = valid.Ships[i];
            for (var i = 0; i < players.Length; i++) players[i] = valid.Players[i];
            if (invalid == "runtime") ships[0] = ships[0] with { Runtime = ships[0].Runtime with { ShieldCurrent = double.NaN } };
            if (invalid == "selection") ships[0] = ships[0] with
            {
                AbilitySelection = [new("unknown-ability", AbilitySourceKind.Grant, "support")]
            };
            if (invalid == "movement") ships[0] = ships[0] with { Movement = ships[0].Movement with { ConfigurationRevision = -1 } };
            if (invalid == "fixture") ships[0] = ships[0] with { Movement = ships[0].Movement with { ActiveFixture = (FixtureKind)255 } };
            if (invalid == "items") ships[0] = ships[0] with
            {
                Inventory = new ItemContainerState(ships[0].Equipment!.Id, ships[0].Inventory!.Revision,
                    ships[0].Inventory!.GrowthChunk, ships[0].Inventory!.Slots)
            };
            if (invalid == "topology") players[1] = players[1] with { Binding = players[1].Binding with { Entity = players[0].Binding.Entity } };
            if (invalid == "expired") ships[1] = ships[1] with
            {
                Runtime = ships[1].Runtime with
                {
                    Behaviours = new[] { ships[1].Runtime.Behaviours[0] with { Deadline = valid.CompletedTick } }
                }
            };
            var malformed = new RestoredWorldState(valid.CompletedTick, invalid == "sequence" ? 0 : valid.AbilitySequence, valid.NextSpawnIndex, ships, players);
            var publications = 0;
            target.EntitySpawned += _ => publications++;
            var sourceInventory = source.Players[1].InventoryController!.InventorySnapshot;
            Assert.Throws<ArgumentException>(() => target.RestoreState(malformed));
            Assert.That(target.Entities, Is.Empty);
            Assert.That(target.Players, Is.Empty);
            Assert.That(target.ItemStore.IsEmpty, Is.True);
            Assert.That(target.GetChildCount(), Is.Zero);
            Assert.That(publications, Is.Zero);
            Assert.That(source.Entities.Count, Is.EqualTo(3));
            Assert.That(source.Players[1].InventoryController!.InventorySnapshot, Is.SameAs(sourceInventory));
            Assert.That(source.Players[2].ControlledShip!.ShipRuntime.Shield.Current, Is.EqualTo(37));
            target.RestoreState(valid);
            Assert.That(target.Entities.Count, Is.EqualTo(3));
            Assert.That(target.Players.Count, Is.EqualTo(2));
            Assert.That(publications, Is.EqualTo(3));
            Assert.That(target.Players[2].ControlledShip!.ShipRuntime.Shield.Current, Is.EqualTo(37));
        }
        finally
        {
            abilities.Dispose();
            target.Clear(); target.Free();
            source.Clear(); source.Free();
        }
    }

    private static GameWorld CreateSource(out AbilityRuntime abilities)
    {
        using var initial = new InventoryController();
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        abilities = new AbilityRuntime(GameplayDefinitions.Current);
        try
        {
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
            world.ApproveSpawn(1, PlayerStartupData.Create());
            world.ApproveSpawn(2, PlayerStartupData.Create());
            world.SpawnEntity(new EntitySpawnRecord(Guid.NewGuid().ToString("N"), "fighter", new Vector2(900, 800), .25f, new Vector2(7, 3)));
            var second = world.Players[2].ControlledShip!;
            Assert.That(world.ItemStore.CreateItems(world.Players[1].InventoryController!.ItemContainer, "ion_thruster", 2), Is.EqualTo(InventoryResult.Success));
            Assert.That(world.ItemStore.CreateItems(world.Players[2].InventoryController!.ItemContainer, "plasma_field_deflector", 1), Is.EqualTo(InventoryResult.Success));
            second.ShipRuntime.SetFaction(3);
            Assert.That(abilities.Activate("shieldCapacityBoost", new(second.ShipRuntime, second.ShipRuntime, 0), 100), Is.EqualTo(AbilityActivationResult.Accepted));
            second.ShipRuntime.AdvanceResources(120);
            second.ShipRuntime.SetShieldCurrent(37);
            second.Teleport(new Vector2(120, 240), .5f, new Vector2(3, 4));
            second.SetInput(new ShipInputState(Vector2.Right, .5f, true, false, false, true));
            foreach (var ship in world.Entities.Values) ship.RefreshMovementConfiguration();
            return world;
        }
        catch
        {
            abilities.Dispose();
            world.Clear(); world.Free();
            throw;
        }
    }

    private static void AssertContainer(ItemStore store, ItemContainer actual, ItemContainerState saved)
    {
        Assert.That(actual.Id, Is.EqualTo(saved.Id));
        Assert.That(actual.Revision, Is.EqualTo(saved.Revision));
        Assert.That(actual.Capacity, Is.EqualTo(saved.Slots.Count));
        for (var i = 0; i < saved.Slots.Count; i++)
        {
            Assert.That(actual.Slots[i], Is.EqualTo(saved.Slots[i]?.Id));
            if (saved.Slots[i] is not { } expected) continue;
            var item = store.GetItem(expected.Id);
            Assert.That(item.DefinitionId, Is.EqualTo(expected.DefinitionId));
            Assert.That(item.Count, Is.EqualTo(expected.Count));
            Assert.That(store.GetLocation(item.Id), Is.EqualTo(new ItemLocation(saved.Id, i)));
        }
    }
}
