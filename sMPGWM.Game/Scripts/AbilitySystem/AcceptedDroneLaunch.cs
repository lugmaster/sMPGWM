using System;
using Godot;

namespace sMPGWM.Scripts.AbilitySystem;

public readonly record struct AcceptedDroneLaunch(Guid Session, long Tick, long Sequence, int Caster, int Target,
    int ItemIndex, Vector2 Origin);
