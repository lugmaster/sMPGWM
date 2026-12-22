using Godot;
using sMPGWM.Scripts.EquipmentSystem;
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
        var equipment = ship.EquipmentController;
        var first = equipment.FindSlot("weapon_1");
        var second = equipment.FindSlot("weapon_2");
        ItemFixture.MoveAway(equipment.ItemStore, equipment.ItemContainer, first, second);
        ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, first, "rocket_launcher_mk1");
        ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, second, "laser_mk1");
        equipment.ApplyWeaponGroupDefinition(["weapon_1"], ["weapon_2"]);
        var center = new Vector2(220, 350);
        ship.ShipPresentation.Present(center, 0);
        var ranges = new WeaponRange[WeaponRange.Capacity];
        Assert.That(WeaponRange.Write(ship, ranges), Is.EqualTo(2));
        Assert.That(ranges[0], Is.EqualTo(new WeaponRange(center, 2250)));
        Assert.That(ranges[1], Is.EqualTo(new WeaponRange(center, 1200)));

        equipment.ApplyWeaponGroupDefinition(["weapon_1"], []);
        Assert.That(WeaponRange.Write(ship, ranges), Is.EqualTo(1));
        Assert.That(ranges[0].Radius, Is.EqualTo(2250));

        ItemFixture.MoveAway(equipment.ItemStore, equipment.ItemContainer, first);
        ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, first, "laser_mk2");
        equipment.ApplyWeaponGroupDefinition(["weapon_1", "weapon_2"], ["weapon_2"]);
        Assert.That(WeaponRange.Write(ship, ranges), Is.EqualTo(1));
        Assert.That(ranges[0].Radius, Is.EqualTo(1200));
        var points = new Vector2[WeaponSlotPolicy.MaxSlots];
        Assert.That(WeaponRange.WriteCrosshairs(ship, points), Is.EqualTo(2));
        Assert.That(points[0], Is.Not.EqualTo(points[1]));

        Assert.That(ship.ShipRuntime.TryToggleWeaponSystems(1), Is.True);
        Assert.That(WeaponRange.Write(ship, ranges), Is.Zero);
    }

    [TestCase(Mathf.Pi / 2)]
    [TestCase(-2.31f)]
    public void CrosshairsMeetTheRangeCircleAlongEachMuzzlesFiringLine(float angle)
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = world.Players[1].ControlledShip!;
        var equipment = ship.EquipmentController;
        var first = equipment.FindSlot("weapon_1");
        var second = equipment.FindSlot("weapon_2");
        ItemFixture.MoveAway(equipment.ItemStore, equipment.ItemContainer, first, second);
        var points = new Vector2[WeaponSlotPolicy.MaxSlots];
        Assert.That(WeaponRange.WriteCrosshairs(ship, points), Is.Zero);

        var center = new Vector2(220, 350);
        ship.ShipPresentation.Present(center, angle);
        ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, second, "laser_mk1");
        equipment.ApplyWeaponGroupDefinition([], ["weapon_2"]);
        AssertPoints(1200, 1200);
        ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, first, "rocket_launcher_mk1");
        equipment.ApplyWeaponGroupDefinition(["weapon_1"], ["weapon_2"]);
        AssertPoints(2250, 1200);
        equipment.ApplyWeaponGroupDefinition([], ["weapon_2"]);
        AssertPoints(1200, 1200);
        equipment.ApplyWeaponGroupDefinition([], []);
        Assert.That(WeaponRange.WriteCrosshairs(ship, points), Is.Zero);
        equipment.ApplyWeaponGroupDefinition(["weapon_1"], ["weapon_2"]);
        Assert.That(ship.ShipRuntime.TryToggleWeaponSystems(1), Is.True);
        Assert.That(WeaponRange.WriteCrosshairs(ship, points), Is.Zero);
        Assert.That(ship.ShipRuntime.TryToggleWeaponSystems(ship.ShipRuntime.WeaponReactivationTick), Is.True);
        AssertPoints(2250, 1200);

        void AssertPoints(float firstRange, float secondRange)
        {
            Assert.That(WeaponRange.WriteCrosshairs(ship, points), Is.EqualTo(2));
            var fixtures = ship.ShipRuntime.WeaponFixturePoints;
            for (var i = 0; i < points.Length; i++)
            {
                var local = (points[i] - center).Rotated(-angle);
                Assert.That(local.X, Is.GreaterThan(fixtures[i].X));
                Assert.That(local.Y, Is.EqualTo(fixtures[i].Y).Within(.001f));
                Assert.That(local.Length(), Is.EqualTo(i == 0 ? firstRange : secondRange).Within(.001f));
            }
        }
    }

    [Test]
    public void SelectedEnemyMovesEachCrosshairAlongItsOwnLineBetweenThirtyAndOneHundredPercent()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = world.Players[1].ControlledShip!;
        var equipment = ship.EquipmentController;
        var first = equipment.FindSlot("weapon_1");
        var second = equipment.FindSlot("weapon_2");
        ItemFixture.MoveAway(equipment.ItemStore, equipment.ItemContainer, first, second);
        ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, first, "rocket_launcher_mk1");
        ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, second, "laser_mk1");
        equipment.ApplyWeaponGroupDefinition(["weapon_1"], ["weapon_2"]);

        var center = new Vector2(220, 350);
        const float angle = -2.31f;
        ship.ShipPresentation.Present(center, angle);
        var points = new Vector2[WeaponSlotPolicy.MaxSlots];
        Assert.That(WeaponRange.WriteCrosshairs(ship, points), Is.EqualTo(2));
        var left = (points[0] - center).Rotated(-angle);
        var right = (points[1] - center).Rotated(-angle);
        CheckDepth(3500, left.X, right.X);
        CheckDepth(1600, 1600, right.X);
        CheckDepth(900, 900, 900);
        CheckDepth(500, .30f * left.X, 500);
        CheckDepth(10, .30f * left.X, .30f * right.X);
        CheckDepth(-500, .30f * left.X, .30f * right.X);

        void CheckDepth(float depth, float firstDepth, float secondDepth)
        {
            var target = center + new Vector2(depth, 320).Rotated(angle);
            Assert.That(WeaponRange.WriteCrosshairs(ship, points, target), Is.EqualTo(2));
            var firstPoint = (points[0] - center).Rotated(-angle);
            var secondPoint = (points[1] - center).Rotated(-angle);
            Assert.That(firstPoint.DistanceTo(new Vector2(firstDepth, left.Y)), Is.LessThan(.001f));
            Assert.That(secondPoint.DistanceTo(new Vector2(secondDepth, right.Y)), Is.LessThan(.001f));
        }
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
