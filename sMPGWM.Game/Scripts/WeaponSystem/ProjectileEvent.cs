using System;
using Godot;

namespace sMPGWM.Scripts.WeaponSystem;

public readonly record struct ProjectileEvent(Guid Session, long Tick, ulong Item, long Sequence,
    int Entity, long Generation, int Muzzle, int Profile, Vector2 Origin, Vector2 Velocity,
    double DurationTicks, Vector2 Position, Vector2 Normal, bool ShieldContact, ProjectileEventKind Kind);
