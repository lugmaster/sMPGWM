using System;
using Godot;

namespace sMPGWM.Scripts.WeaponSystem;

public readonly record struct AcceptedShot(Guid Session, long Tick, ulong Item, int Entity,
    long Generation, long Sequence, int Profile, int Muzzle, Vector2 Origin, Vector2 Endpoint,
    Vector2 Normal, bool Hit, bool ShieldContact)
{
    internal bool TargetContact { get; init; }
    internal ShieldImpact ShieldImpact { get; init; }

    // Negative entity slots identify turrets. Their generation slot holds a ship index or negated station ID.
    public const int TurretEntity = -1;
    public bool IsTurret => Entity < 0;
    internal int TurretIndex => TurretEntity - Entity;
    internal long TurretOwner => Generation;
}
