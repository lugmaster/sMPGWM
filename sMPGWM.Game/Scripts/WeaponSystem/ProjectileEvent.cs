using System;
using Godot;

namespace sMPGWM.Scripts.WeaponSystem;

public readonly record struct ProjectileEvent(Guid Session, long Tick, ulong Item, long Sequence,
    int Entity, long Generation, int Muzzle, int Profile, Vector2 Origin, Vector2 Velocity,
    double DurationTicks, Vector2 Position, Vector2 Normal, bool ShieldContact, ProjectileEventKind Kind)
{
    internal bool TargetContact { get; init; }
    internal ShieldImpact ShieldImpact { get; init; }

    // Ability instances and physical weapons use disjoint identities in the same event stream.
    internal const ulong AbilityFlag = 1UL << 63;
    internal bool IsAbility => (Item & AbilityFlag) != 0;
    internal static bool ValidSource(ulong item, long sequence) =>
        (item & ~AbilityFlag) is > 0 and < long.MaxValue && sequence is > 0 and < long.MaxValue &&
        ((item & AbilityFlag) == 0 || sequence == 1);
}
