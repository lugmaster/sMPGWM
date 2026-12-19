using Godot;

namespace sMPGWM.Scripts.ShipSystem;

internal readonly record struct ShieldContact(long Revision, Vector2 LocalPoint)
{
    internal bool IsValidFor(long confirmedRevision) =>
        this == default || Revision > 0 && Revision <= confirmedRevision && LocalPoint.IsFinite();
}
