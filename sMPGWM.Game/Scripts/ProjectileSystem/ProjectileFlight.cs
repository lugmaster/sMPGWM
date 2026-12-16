using System;
using Godot;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.ProjectileSystem;

public readonly record struct ProjectileFlight(string ShooterId, int FactionId, long Generation,
    ulong Item, long Sequence, int Muzzle, int Profile, long LaunchTick, Vector2 Origin, Vector2 Velocity,
    double DurationTicks, DamageRequest Damage)
{
    internal Vector2 PositionAt(long tick) =>
        Origin + Velocity * (float)(Math.Min(tick - LaunchTick, DurationTicks) * SimulationTiming.DeltaSeconds);

    internal ProjectileEvent StartEvent(Guid session, int entity, ProjectileEventKind kind) =>
        new(session, LaunchTick, Item, Sequence, entity, Generation, Muzzle, Profile, Origin,
            Velocity, DurationTicks, Origin, default, false, kind);
}
