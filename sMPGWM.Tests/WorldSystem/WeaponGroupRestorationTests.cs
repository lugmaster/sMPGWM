using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.LoadoutSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class WeaponGroupRestorationTests
{
    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void WorldCapturePreservesWeaponConfigurationBeforePublishingRestoredShips(bool primary, bool secondary)
    {
        var source = new GameWorld { AuthoritativeItems = true, Loadout = new DevelopmentLoadout() };
        var target = new GameWorld
        {
            AuthoritativeItems = true,
            Loadout = new CallbackLoadout((_, _) => Assert.Fail("Restoration reapplied startup groups."))
        };
        try
        {
            var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
            root.AddChild(source);
            root.AddChild(target);
            source.ApproveSpawn(1, PlayerStartupData.Create());
            var equipment = source.Players[1].ControlledShip!.EquipmentController;
            ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, equipment.FindSlot("weapon_2"), "vulcan_mk2");
            var bindings = equipment.EquipmentSnapshot.WeaponGroupConfiguration.Bindings;
            Assert.That(bindings.Count, Is.EqualTo(2));
            foreach (var binding in bindings)
                Assert.That(equipment.SetWeaponGroups(binding.Slot, binding.Item, equipment.Revision, primary, secondary),
                    Is.AnyOf(TransferResult.Success, TransferResult.NoChange));
            var saved = source.CaptureState(0, 0);
            var savedShip = saved.Ships[0];
            Assert.That(savedShip.WeaponGroupConfiguration.Bindings, Is.EqualTo(equipment.EquipmentSnapshot.WeaponGroupConfiguration.Bindings));
            var published = 0;
            target.EntitySpawned += ship =>
            {
                Assert.That(ship.EquipmentController.EquipmentSnapshot.WeaponGroupConfiguration.Bindings, Is.EqualTo(savedShip.WeaponGroupConfiguration.Bindings));
                Assert.That(ship.EquipmentController.Revision, Is.EqualTo(savedShip.Equipment!.Revision));
                published++;
            };
            target.RestoreState(saved);
            target.ApproveSpawn(1, PlayerStartupData.Create());
            Assert.That(published, Is.EqualTo(1));
            var restored = target.Players[1].ControlledShip!.EquipmentController;
            Assert.That(restored.EquipmentSnapshot.WeaponGroupConfiguration.Bindings, Is.EqualTo(savedShip.WeaponGroupConfiguration.Bindings));
            var recaptured = target.CaptureState(0, 0);
            Assert.That(recaptured.Ships[0].WeaponGroupConfiguration.Bindings, Is.EqualTo(savedShip.WeaponGroupConfiguration.Bindings));
            Assert.That(recaptured.Ships[0].Equipment!.Revision, Is.EqualTo(savedShip.Equipment!.Revision));
        }
        finally
        {
            target.Clear();
            target.Free();
            source.Clear();
            source.Free();
        }
    }
}
