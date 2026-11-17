using System;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.MovementSystem;

public readonly record struct MovementConfiguration(
    float Speed, float AfterBurnerSpeed, float RotationSpeed, float Acceleration,
    float AfterBurnerAcceleration, float Mass, bool HasEngine, bool OperatingPermission)
{
    public static MovementConfiguration FromStats(ResolvedShipStats stats, bool hasEngine, bool operatingPermission) =>
        new(stats.Speed, stats.AfterBurnerSpeed, stats.RotationSpeed, stats.Acceleration,
            stats.AfterBurnerAcceleration, (float)stats.Mass, hasEngine, operatingPermission);

    public bool IsValid => (!OperatingPermission || HasEngine) && float.IsFinite(Speed) && Speed >= 0 &&
        float.IsFinite(AfterBurnerSpeed) && AfterBurnerSpeed >= 0 &&
        float.IsFinite(RotationSpeed) && RotationSpeed >= 0 &&
        float.IsFinite(Acceleration) && Acceleration >= 0 &&
        float.IsFinite(AfterBurnerAcceleration) && AfterBurnerAcceleration >= 0 &&
        float.IsFinite(Mass) && Mass >= 0 && Mass <= float.MaxValue / 2 &&
        (HasEngine || Speed == 0 && AfterBurnerSpeed == 0 && RotationSpeed == 0 && Acceleration == 0 && AfterBurnerAcceleration == 0);
}
