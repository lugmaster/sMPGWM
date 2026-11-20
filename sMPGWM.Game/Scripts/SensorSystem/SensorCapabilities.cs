using System;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.SensorSystem;

internal readonly record struct SensorCapabilities(double RadarRadius, double ScannerRadius)
{
    internal static SensorCapabilities Read(EquipmentSnapshot equipment)
    {
        var radar = -1d;
        var scanner = -1d;
        var slots = equipment.Slots;
        for (var i = 0; i < slots.Count; i++)
        {
            if (slots[i]?.ItemDefinition is RadarItemDefinition r && double.IsFinite(r.Radius) && r.Radius >= 0)
                radar = r.Radius;
            if (slots[i]?.ItemDefinition is ScannerItemDefinition s && double.IsFinite(s.Radius) && s.Radius >= 0)
                scanner = s.Radius;
        }
        return new(radar, scanner);
    }

    internal bool Detects(double distanceSquared) => InRange(distanceSquared, RadarRadius);
    internal bool Scans(double distanceSquared) => Detects(distanceSquared) && InRange(distanceSquared, ScannerRadius);
    private static bool InRange(double distanceSquared, double radius) => radius >= 0 && distanceSquared <= radius * radius;
}
