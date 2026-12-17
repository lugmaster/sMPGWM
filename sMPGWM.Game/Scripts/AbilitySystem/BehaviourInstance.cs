using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.AbilitySystem;

public readonly record struct BehaviourInstance(string DefinitionId, long RuntimeId, long Deadline)
{
    public string? CasterId { get; init; }
    public int Faction { get; init; }
    public TargetCategories AffectedTargets { get; init; }
    public long NextTick { get; init; }
    public int EarnedTicks { get; init; }
    public bool Suppressed { get; init; }
    public long FadeDeadline { get; init; }
    public BehaviourSource Source { get; init; }
    public bool IsSourceBound => Source.Kind != BehaviourSourceKind.None;
    internal bool ValidFor(GameplayDataSystem.GameplayCatalogues data, long tick,
        System.Collections.Generic.IReadOnlyList<BehaviourInstance> active, int count)
    {
        if (RuntimeId is <= 0 or long.MaxValue || !HasValidLifetime || string.IsNullOrEmpty(DefinitionId) ||
            !data.AbilityDefinitions.TryGetBehaviour(DefinitionId, out var prepared)) return false;
        var definition = prepared.Definition;
        if (IsSourceBound != (definition.Lifetime.Kind == BehaviourLifetimeKind.UntilRemoved) ||
            (Source.Kind == BehaviourSourceKind.Area) != (definition.ContinuousDamage != null) ||
            Source.Kind == BehaviourSourceKind.Cloud && Source.Index != data.Behaviours.GetIndexById(DefinitionId) + 1 ||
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
            if (!IsSourceBound && definition.Stacking.Policy != StackingPolicy.RefreshDuration)
            {
                var elapsed = tick - (Deadline - prepared.DurationTicks);
                if (EarnedTicks > elapsed / prepared.Interval ||
                    NextTick - tick != prepared.Interval - elapsed % prepared.Interval) return false;
            }
        }
        var matches = 0;
        for (var i = 0; i < count; i++)
        {
            if (active[i].RuntimeId == RuntimeId) return false;
            if (active[i].DefinitionId == DefinitionId && active[i].Source == Source) matches++;
        }
        return matches == 0 || definition.Stacking.Policy == StackingPolicy.Independent &&
            matches < (definition.Stacking.MaxStacks ?? ShipSystem.ShipRuntime.MaxBehaviours);
    }

    public bool HasValidLifetime => Faction >= 0 && AffectedTargets.IsValid() && NextTick >= 0 && EarnedTicks >= 0 && FadeDeadline >= 0 &&
        (FadeDeadline == 0 || Source.Kind == BehaviourSourceKind.Cloud) && Source.IsValid && (IsSourceBound ? Deadline == 0 : Deadline > 0);
}
