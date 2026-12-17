using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.ShipSystem;

public partial class ShipController
{
    private EquipmentSnapshot? _sensorEquipmentSnapshot;
    private SensorCapabilities _sensorCapabilities;
    private bool _presentingCloak, _presentingBlock;
    internal CloakRadarSample? CloakPing { get; private set; }

    internal void UpdateCloakPing(long tick)
    {
        if (!ShipRuntime.IsCloaked) return;
        var start = ShipRuntime.Hightech.CloakStartTick;
        if (tick < start) return;
        var age = (tick - start) % CloakRadarSample.Interval;
        if (age >= CloakRadarSample.Duration) CloakPing = null;
        else if (CloakPing?.Tick != tick - age) CloakPing = new(tick - age, GlobalPosition);
    }

    private void RefreshDefensePresentation()
    {
        if (_presentingCloak == ShipRuntime.IsCloaked && _presentingBlock == ShipRuntime.IsBlocking) return;
        _presentingCloak = ShipRuntime.IsCloaked;
        _presentingBlock = ShipRuntime.IsBlocking;
        if (!_presentingCloak) CloakPing = null;
        else UpdateCloakPing(ShipRuntime.AuthoritativeTick);
        ShipPresentation.ShowDefenses((GetParent() as GameWorld)?.LocalParticipant?.ControlledShip);
    }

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
