using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.SensorSystem;

internal readonly record struct SensorCapabilities(double Range)
{
    internal static SensorCapabilities Read(EquipmentSnapshot equipment)
    {
        var slots = equipment.Slots;
        for (var i = 0; i < slots.Count; i++)
        {
            if (slots[i]?.ItemDefinition is RadarScannerItemDefinition sensor)
                return new(sensor.Range);
        }
        return new(-1);
    }

    internal bool InRange(double distanceSquared) => Range >= 0 && distanceSquared <= Range * Range;
}
