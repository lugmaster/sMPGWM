using System;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Scripts.WeaponSystem;

internal readonly record struct WeaponRange(Vector2 Center, float Radius)
{
    internal const int Capacity = WeaponSlotPolicy.MaxSlots + TurretLoadout.MaxTurrets;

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
                var binding = bindings[i];
                if (!binding.Primary && !binding.Secondary) continue;
                var item = equipment.Slots[binding.Slot];
                if (item?.WeaponExecutionPlan is not { } weapon || item.Id != binding.Item) continue;
                var radius = weapon.ProjectileSpeed > 0
                    ? weapon.ProjectileSpeed * (float)(weapon.FlightDurationTicks * SimulationTiming.DeltaSeconds)
                    : (float)weapon.Definition.Range;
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
