using Godot;

namespace sMPGWM.Scripts.WeaponSystem;

internal readonly record struct ShieldImpact(int Entity, Vector2 LocalPoint)
{
    // Station shields have contact effects but no ship to attach a ripple to.
    internal bool IsValid(bool shieldContact) =>
        this == default || shieldContact && Entity > 0 && LocalPoint.IsFinite();
}
