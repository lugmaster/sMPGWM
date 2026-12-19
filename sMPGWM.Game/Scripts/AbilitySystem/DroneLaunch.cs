using Godot;

namespace sMPGWM.Scripts.AbilitySystem;

internal readonly record struct DroneLaunch(long Tick, long Sequence, string Caster, string Target, int ItemIndex,
    Vector2 Origin);
