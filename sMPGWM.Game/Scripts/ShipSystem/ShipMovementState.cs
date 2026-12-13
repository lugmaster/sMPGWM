using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.MovementSystem;

namespace sMPGWM.Scripts.ShipSystem;

/// <summary>Session restoration keeps control preferences. Held input and presentation start neutral.</summary>
public readonly record struct ShipMovementState(bool AutomaticBraking, FixtureKind ActiveFixture,
    long DiscontinuityRevision, long ConfigurationRevision, MovementConfiguration Configuration)
{
    public bool MovementEnabled => Configuration.OperatingPermission;
}
