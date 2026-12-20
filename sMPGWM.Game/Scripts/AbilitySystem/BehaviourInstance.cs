using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.AbilitySystem;

public readonly record struct BehaviourInstance(string DefinitionId, long RuntimeId, long Deadline)
{
    public string? CasterId { get; init; }
    public int Faction { get; init; }
    public TargetCategories AffectedTargets { get; init; }
    public EffectSource SourceId { get; init; }
    public AbilityDefinition? Ability { get; init; }
    public int EffectIndex { get; init; }
    internal AbilityStackingPolicy Policy => Ability?.StackingPolicy ?? AbilityStackingPolicy.Default;
    internal StackIdentity StackGroup => new(EffectIndex, SourceId, EffectIndex == 0 ? DefinitionId : null);
    public long NextTick { get; init; }
    public int EarnedTicks { get; init; }
    public bool Suppressed { get; init; }
    public long FadeDeadline { get; init; }
    public BehaviourSource Source { get; init; }
    public bool IsSourceBound => Source.Kind != BehaviourSourceKind.None;
    internal bool CoveredBy(in TemporaryArea area) =>
        (Ability?.StackingPolicy.Independent != true || Source.Index == area.Id) && StackGroup == area.StackGroup;

    internal bool Matches(in StackIdentity group, BehaviourSource source) =>
        (source.Kind == BehaviourSourceKind.Area ? source == Source : source.Kind == Source.Kind) && StackGroup == group;
    internal bool ValidFor(GameplayDataSystem.GameplayCatalogues data, long tick,
        System.Collections.Generic.IReadOnlyList<BehaviourInstance> active, int count)
    {
        if (RuntimeId is <= 0 or long.MaxValue || !HasValidLifetime || string.IsNullOrEmpty(DefinitionId) ||
            !data.AbilityDefinitions.TryGetBehaviour(DefinitionId, out var prepared)) return false;
        var definition = prepared.Definition;
        if (SourceId > EffectSource.Weapon || (uint)EffectIndex > data.Effects.All.Count ||
            Ability != null && !data.AbilityDefinitions.TryGetById(Ability.Id, out _)) return false;
        if (EffectIndex > 0 && data.Effects.All[EffectIndex - 1] switch
            {
                ApplyBehaviourEffect apply => apply.BehaviourId != DefinitionId,
                CreateAreaEffect cloud => cloud.BehaviourId != DefinitionId,
                DeployOrbEffect orb => orb.BehaviourId != DefinitionId,
                _ => true
            }) return false;
        if (IsSourceBound != (definition.Lifetime.Kind == BehaviourLifetimeKind.UntilRemoved) ||
            (Source.Kind == BehaviourSourceKind.Area) != (definition.ContinuousDamage != null) ||
            Source.Kind == BehaviourSourceKind.Area && (SourceId != EffectSource.None || Ability != null || EffectIndex != 0) ||
            !IsSourceBound && (Deadline <= tick || Deadline - tick > prepared.DurationTicks) ||
            Suppressed && definition.BlockedPolicy != BlockedBehaviourPolicy.Suppress ||
            FadeDeadline != 0 && (FadeDeadline <= tick || FadeDeadline - tick > prepared.FadeTicks)) return false;
        if (prepared.Interval == 0)
        {
            if (NextTick != 0 || EarnedTicks != 0) return false;
        }
        else
        {
            if (NextTick <= tick || NextTick - tick > prepared.Interval) return false;
            if (!IsSourceBound && Policy.Mode != StackMode.RefreshDuration)
            {
                var elapsed = tick - (Deadline - prepared.DurationTicks);
                if (EarnedTicks > elapsed / prepared.Interval ||
                    NextTick - tick != prepared.Interval - elapsed % prepared.Interval) return false;
            }
        }
        var matches = 0;
        var group = StackGroup;
        for (var i = 0; i < count; i++)
        {
            if (active[i].RuntimeId == RuntimeId) return false;
            if (!active[i].Matches(group, Source)) continue;
            if (IsSourceBound && Source == active[i].Source) return false;
            matches++;
        }
        return matches == 0 || Policy.Independent && matches < Policy.MaxStacks;
    }

    public bool HasValidLifetime => Faction >= 0 && AffectedTargets.IsValid() && NextTick >= 0 && EarnedTicks >= 0 && FadeDeadline >= 0 &&
        (FadeDeadline == 0 || Source.Kind == BehaviourSourceKind.Cloud) && Source.IsValid && (IsSourceBound ? Deadline == 0 : Deadline > 0);
}
