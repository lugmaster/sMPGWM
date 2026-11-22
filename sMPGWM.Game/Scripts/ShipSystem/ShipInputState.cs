using Godot;
using sMPGWM.Scripts.EquipmentSystem;

namespace sMPGWM.Scripts.ShipSystem;

public readonly record struct ShipInputState(Vector2 Direction, float AimAngle, bool HasAim, bool Afterburner, bool Brake, bool AutomaticBraking,
    byte FireMask = 0, long WeaponRevision = 0)
{
    public FixtureKind ActiveFixture { get; init; }
}
