using System;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.ProjectileSystem;

public readonly record struct ProjectileFlight(string ShooterId, int FactionId, long Generation,
    ulong Item, long Sequence, int Muzzle, int Profile, long LaunchTick, Vector2 Origin, Vector2 Velocity,
    double DurationTicks, DamageRequest Damage, TargetCategories Targets, TargetCategories AffectedTargets)
{
    private const int CorrectionInterval = 4;
    internal Guid ShooterInstanceId { get; init; }
    internal long AttackerAccountId { get; init; }
    internal TargetCategories AllowedTargets { get; init; } = TargetCategories.All;
    // Launch selection survives trigger release, target changes and broken guidance.
    internal long SelectedStationId { get; init; }
    internal ProjectileTarget Target { get; init; }
    internal ProjectileDefinition? Definition { get; init; }
    internal EffectSource SourceId { get; init; } = EffectSource.Weapon;
    internal bool IgnoreShooterUntilClear { get; init; }
    internal long SegmentTick { get; private init; } = LaunchTick;
    internal Vector2 SegmentOrigin { get; private init; } = Origin;
    private double RemainingTicks => DurationTicks - (SegmentTick - LaunchTick);

    internal Vector2 PositionAt(long tick) => tick == SegmentTick ? SegmentOrigin :
        SegmentOrigin + Velocity * (float)(Math.Min(tick - SegmentTick, RemainingTicks) * SimulationTiming.DeltaSeconds);

    internal ProjectileFlight Steer(GameWorld world, Vector2 position, long previousTick, long tick)
    {
        if (Definition?.Flight.Guidance is not { } guidance ||
            !Target.TryGetPosition(world, ShooterId, FactionId, Targets & AllowedTargets, out var target))
            return this with { Target = default };
        var offset = target - position;
        if (offset.IsZeroApprox()) return this;
        var angle = Velocity.AngleTo(offset);
        if (Mathf.Abs(angle) > Mathf.DegToRad(guidance.BreakAngleDegrees))
            return this with { Target = default };
        if (Mathf.IsZeroApprox(angle)) return this;
        var steps = Math.Min(tick - previousTick, DurationTicks - (previousTick - LaunchTick));
        var seconds = (float)(steps * SimulationTiming.DeltaSeconds);
        var limit = Mathf.DegToRad(guidance.TurnRateDegreesPerSecond) * seconds;
        var velocity = Velocity.Rotated(Mathf.Clamp(angle, -limit, limit)).Normalized() * (float)Definition.Flight.Speed;
        return this with { SegmentTick = tick, SegmentOrigin = position + velocity * seconds, Velocity = velocity };
    }

    internal bool CorrectionDue(long tick) => SegmentTick > LaunchTick &&
        (tick - LaunchTick) % CorrectionInterval == 0 && tick - SegmentTick < CorrectionInterval;

    internal ProjectileEvent StartEvent(Guid session, int entity, ProjectileEventKind kind) =>
        new(session, SegmentTick, Item, Sequence, entity, Generation, Muzzle, Profile, SegmentOrigin,
            Velocity, RemainingTicks, SegmentOrigin, default, false, kind);
}
