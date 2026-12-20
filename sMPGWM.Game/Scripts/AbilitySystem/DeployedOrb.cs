using System;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Scripts.AbilitySystem;

public readonly record struct DeployedOrb(long Id, int Ability, long Owner, string? CasterId, int Faction,
    Vector2 CasterPosition, Vector2 Destination, long LaunchTick, long DetonationTick = -1)
{
    public EffectSource SourceId { get; init; }
    internal Vector2 LaunchPosition => CasterPosition + Vector2.Up * 48;
    internal bool Active => DetonationTick == -1;

    internal bool IsUnique(ReadOnlySpan<TemporaryArea> areas, ReadOnlySpan<DeployedOrb> others)
    {
        foreach (ref readonly var area in areas)
            if (area.Id == Id) return false;
        foreach (ref readonly var other in others)
            if (other.Id == Id || Active && other.Active && other.Owner == Owner && other.Ability == Ability) return false;
        return true;
    }

    internal DeployOrbEffect Effect(GameplayCatalogues data) =>
        (DeployOrbEffect)data.Effects.GetById(data.AbilityDefinitions.All[Ability].EffectId);

    internal Vector2 PositionAt(double tick, DeployOrbEffect effect)
    {
        var elapsed = Math.Max(0, (Active ? tick : Math.Min(tick, DetonationTick)) - LaunchTick);
        return LaunchPosition.MoveToward(Destination, (float)(elapsed * SimulationTiming.DeltaSeconds * effect.Speed));
    }

    internal bool IsValid(GameplayCatalogues data, long tick)
    {
        if (Id is <= 0 or long.MaxValue || Owner is <= 0 or long.MaxValue || Faction < 0 ||
            SourceId > EffectSource.Weapon ||
            !LaunchPosition.IsFinite() || !Destination.IsFinite() || LaunchTick < 0 || LaunchTick > tick ||
            (uint)Ability >= data.AbilityDefinitions.All.Count ||
            !data.AbilityDefinitions.TryGetPlan(data.AbilityDefinitions.All[Ability].Id, out var plan) ||
            plan.Effect is not DeployOrbEffect effect) return false;
        var lifetime = SimulationTiming.MillisecondsToTicks(effect.DurationMs);
        var range = plan.Targeting.MaxRange!.Value;
        return LaunchTick <= SnapshotEnvelope.MaxTick - lifetime &&
            CasterPosition.DistanceSquaredTo(Destination) <= range * range &&
            (Active ? tick - LaunchTick < lifetime :
                DetonationTick >= LaunchTick && DetonationTick <= tick && DetonationTick - LaunchTick <= lifetime &&
                tick - DetonationTick < SimulationTiming.StepsPerSecond);
    }
}
