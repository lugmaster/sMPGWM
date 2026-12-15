using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.EquipmentSystem;

namespace sMPGWM.Scripts.ShipSystem;

public partial class ShipController
{
    private EquipmentSnapshot? _sensorEquipmentSnapshot;
    private SensorCapabilities _sensorCapabilities;

    internal SensorCapabilities SensorCapabilities
    {
        get
        {
            if (Definition.Enemy != null) return new(-1);
            var snapshot = EquipmentController.EquipmentSnapshot;
            if (ReferenceEquals(_sensorEquipmentSnapshot, snapshot)) return _sensorCapabilities;
            _sensorCapabilities = SensorCapabilities.Read(snapshot);
            _sensorEquipmentSnapshot = snapshot;
            return _sensorCapabilities;
        }
    }
}
