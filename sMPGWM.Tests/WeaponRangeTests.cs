using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class WeaponRangeTests
{
    [Test]
    public void PlayerRangesFollowAssignedWeaponsAndProjectileFlightDistance()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = world.Players[1].ControlledShip!;
        var center = new Vector2(220, 350);
        ship.ShipPresentation.Present(center, 0);
        var ranges = new WeaponRange[WeaponRange.Capacity];
        Assert.That(WeaponRange.Write(ship, ranges), Is.EqualTo(2));
        Assert.That(ranges[0], Is.EqualTo(new WeaponRange(center, 1000)));
        Assert.That(ranges[1], Is.EqualTo(new WeaponRange(center, 4000)));

        var equipment = ship.EquipmentController;
        equipment.ApplyWeaponGroupDefinition([], ["weapon_2"]);
        Assert.That(WeaponRange.Write(ship, ranges), Is.EqualTo(1));
        Assert.That(ranges[0].Radius, Is.EqualTo(4000));

        var slot = equipment.FindSlot("weapon_2");
        ItemFixture.MoveAway(equipment.ItemStore, equipment.ItemContainer, slot);
        ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, slot, "vulcan_mk2");
        equipment.ApplyWeaponGroupDefinition(["weapon_1", "weapon_2"], ["weapon_2"]);
        Assert.That(WeaponRange.Write(ship, ranges), Is.EqualTo(1));
        Assert.That(ranges[0].Radius, Is.EqualTo(1000));

        Assert.That(ship.ShipRuntime.TryToggleWeaponSystems(1), Is.True);
        Assert.That(WeaponRange.Write(ship, ranges), Is.Zero);
    }

    [Test]
    public void EnemyRangesFollowTheDisplayedShipAndItsRotatedTurrets()
    {
        using var context = new TestWorldContext();
        var ship = context.GameWorld.AgentSpawner.Spawn("alien_destroyer", Vector2.Zero, 0, 2);
        var center = new Vector2(220, 350);
        ship.ShipPresentation.Present(center, Mathf.Pi / 2);
        var ranges = new WeaponRange[WeaponRange.Capacity];
        Assert.That(WeaponRange.Write(ship, ranges), Is.EqualTo(3));
        Assert.That(ranges[0], Is.EqualTo(new WeaponRange(center, (float)ship.Definition.Enemy!.Weapon.Range)));
        for (var i = 0; i < ship.Definition.Turrets.Count; i++)
        {
            var pivot = center + ship.Definition.Presentation.TurretPoints[i].Rotated(Mathf.Pi / 2);
            Assert.That(ranges[i + 1].Center.IsEqualApprox(pivot), Is.True);
            Assert.That(ranges[i + 1].Radius, Is.EqualTo((float)ship.Definition.Turrets[i].Range));
        }
    }

    [TestCase("pirate_station_t1", 0)]
    [TestCase("pirate_station_t2", 4)]
    public void StationRangesUseEachMountedTurretPivot(string id, int expected)
    {
        var stations = GameplayDefinitions.Current.SpaceStations;
        var definition = stations.GetById(id);
        var station = new SpaceStationInstance(1, stations.GetIndexById(id), 0, new(250, -210), definition, 0);
        var ranges = new WeaponRange[WeaponRange.Capacity];
        Assert.That(WeaponRange.Write(station, ranges), Is.EqualTo(expected));
        for (var i = 0; i < expected; i++)
        {
            var pivot = station.Position + definition.Presentation.TurretPoints[i];
            Assert.That(ranges[i], Is.EqualTo(new WeaponRange(pivot, (float)definition.Turrets[i].Range)));
        }
    }
}
