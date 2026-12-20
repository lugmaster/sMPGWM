using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.AbilitySystem;

public readonly record struct TemporaryArea(long Id, int Effect, Vector2 Centre, float Radius,
    long Deadline, int Faction, string? CasterId, TargetCategories AffectedTargets)
{
    public EffectSource SourceId { get; init; }
    public AbilityDefinition? Ability { get; init; }
    internal StackIdentity StackGroup => new(Effect + 1, SourceId);
    internal static bool IsValidRadius(float radius) => radius > 0 && radius * radius is > 0 and <= float.MaxValue;

    internal bool IsValid(GameplayCatalogues data, long tick) =>
        Id is > 0 and < long.MaxValue && Faction >= 0 && Centre.IsFinite() &&
        SourceId <= EffectSource.Weapon &&
        AffectedTargets != TargetCategories.None && AffectedTargets.IsValid() && IsValidRadius(Radius) &&
        (uint)Effect < data.Effects.All.Count && data.Effects.All[Effect] is CreateAreaEffect effect &&
        (Ability == null || Ability.EffectId == effect.Id) &&
        Deadline > tick && Deadline <= SnapshotEnvelope.MaxTick &&
        Deadline - tick <= SimulationTiming.MillisecondsToTicks(effect.DurationMs) &&
        Radius == (float)data.Targeting.GetById(effect.TargetingId).Radius!.Value;
}
