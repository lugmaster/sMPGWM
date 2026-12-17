using System;

namespace sMPGWM.Scripts.ShipSystem;

[Flags]
public enum TargetCategories : byte
{
    None = 0,
    Self = 1,
    Allied = 2,
    Neutral = 4,
    Enemy = 8,
    All = Self | Allied | Neutral | Enemy
}
