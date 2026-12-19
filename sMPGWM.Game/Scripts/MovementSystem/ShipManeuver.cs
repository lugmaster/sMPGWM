using System;

namespace sMPGWM.Scripts.MovementSystem;

[Flags]
public enum ShipManeuver : byte
{
    None = 0,
    Forward = 1,
    Reverse = 2,
    StrafeLeft = 4,
    StrafeRight = 8,
    TurnLeft = 16,
    TurnRight = 32
}
