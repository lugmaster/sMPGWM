using Godot;

namespace sMPGWM.Scripts.ShipSystem;

public readonly record struct ShipInputState(Vector2 Direction, float AimAngle, bool HasAim, bool Afterburner, bool Brake, bool AutomaticBraking,
    byte FireMask = 0, long WeaponRevision = 0)
{
    public bool AlignBeforeFire { get; init; }

    // Command only. Positive values are ship indices, negative values are station IDs, zero means no target.
    public long WeaponTarget { get; init; }
}
