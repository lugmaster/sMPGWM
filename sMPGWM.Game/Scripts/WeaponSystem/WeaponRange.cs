using System;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Scripts.WeaponSystem;

internal readonly record struct WeaponRange(Vector2 Center, float Radius)
{
    internal const int Capacity = WeaponSlotPolicy.MaxSlots + TurretLoadout.MaxTurrets;

    private static float AssignedRange(EquipmentSnapshot equipment, WeaponGroupBinding binding)
    {
        if (binding.Mask == 0) return 0;
        var item = equipment.Slots[binding.Slot];
        if (item?.WeaponExecutionPlan is not { } weapon || item.Id != binding.Item) return 0;
        return weapon.ProjectileSpeed > 0
            ? weapon.ProjectileSpeed * (float)(weapon.FlightDurationTicks * SimulationTiming.DeltaSeconds)
            : (float)weapon.Definition.Range;
    }

    internal static int WriteCrosshairs(ShipController ship, Span<Vector2> points, Vector2? hostilePosition = null)
    {
        var runtime = ship.ShipRuntime;
        var fixtures = runtime.WeaponFixturePoints;
        if (!runtime.WeaponsAvailable || runtime.IsEnemy || fixtures.Count == 0) return 0;
        var equipment = ship.EquipmentController.EquipmentSnapshot;
        var groups = equipment.WeaponGroupConfiguration;
        if (groups.AssignedCount == 0) return 0;
        var bindings = groups.Bindings;
        var transform = ship.ShipPresentation.Visuals.GlobalTransform;
        var forward = transform.X.Normalized();
        var sideways = forward.Orthogonal();
        var targetDepth = hostilePosition is { } target ? forward.Dot(target - transform.Origin) : float.PositiveInfinity;
        var count = 0;
        var muzzles = groups.AssignedCount == 1 ? Math.Min(fixtures.Count, WeaponSlotPolicy.MaxSlots) : 1;
        for (var i = 0; i < bindings.Count; i++)
        {
            var range = AssignedRange(equipment, bindings[i]);
            if (range == 0) continue;
            for (var sequence = 1; sequence <= muzzles; sequence++)
            {
                var index = WeaponSlotPolicy.MuzzleIndex(groups.AssignedCount, i, sequence, fixtures.Count);
                // Intersect the muzzle's firing line with the ship-centered range circle.
                var offset = Mathf.Clamp(sideways.Dot(transform.BasisXform(fixtures[index])), -range, range);
                var fullDistance = (float)Math.Sqrt((double)range * range - (double)offset * offset);
                var distance = Mathf.Clamp(targetDepth, fullDistance * GameConfig.MinCrosshairRangeFraction, fullDistance);
                points[count++] = transform.Origin + forward * distance + sideways * offset;
            }
        }
        return count;
    }

    internal static int Write(ShipController ship, Span<WeaponRange> ranges)
    {
        var runtime = ship.ShipRuntime;
        if (!runtime.WeaponsAvailable) return 0;
        var transform = ship.ShipPresentation.Visuals.GlobalTransform;
        var count = 0;
        if (runtime.Enemy is { } enemy)
        {
            // Hostile agents use their authored firing range even for projectile weapons.
            ranges[count++] = new(transform.Origin, (float)enemy.Weapon.Range);
        }
        else
        {
            var equipment = ship.EquipmentController.EquipmentSnapshot;
            var bindings = equipment.WeaponGroupConfiguration.Bindings;
            for (var i = 0; i < bindings.Count; i++)
            {
                var radius = AssignedRange(equipment, bindings[i]);
                if (radius == 0) continue;
                var range = new WeaponRange(transform.Origin, radius);
                if (!ranges[..count].Contains(range)) ranges[count++] = range;
            }
        }
        return count + WriteTurrets(runtime.Turrets, transform, ranges[count..]);
    }

    internal static int Write(SpaceStationInstance station, Span<WeaponRange> ranges) =>
        WriteTurrets(station.Turrets, new Transform2D(0, station.Position), ranges);

    private static int WriteTurrets(MountedTurrets? turrets, Transform2D transform, Span<WeaponRange> ranges)
    {
        if (turrets == null) return 0;
        for (var i = 0; i < turrets.Weapons.Count; i++)
            ranges[i] = new(transform * turrets.Points[i], (float)turrets.Weapons[i].Range);
        return turrets.Weapons.Count;
    }
}
