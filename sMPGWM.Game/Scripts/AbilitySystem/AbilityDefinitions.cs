using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.AbilitySystem;

public sealed class AbilityDefinitions : DefinitionSet<AbilityDefinition>
{
    internal AbilityDefinitions(AbilityDefinition[] definitions, CatalogueSource source) : base(definitions, source) { }
    private readonly Dictionary<string, AbilityExecutionPlan> _plans = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SupportedBehaviour> _behaviours = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _unsupported = new(StringComparer.Ordinal);
    private bool _prepared;
    internal void Prepare(GameplayCatalogues definitions)
    {
        if (_prepared) throw new InvalidOperationException("Abilities already prepared.");
        _prepared = true;
        foreach (var ability in definitions.AbilityDefinitions.All)
        {
            var reason = AbilityPreparer.Prepare(definitions, ability, out var plan);
            if (reason == null)
            {
                _plans.Add(ability.Id, plan!);
                if (plan!.Behaviour is { } behaviour)
                    _behaviours.TryAdd(behaviour.Definition.Id, behaviour);
            }
            else _unsupported.Add(ability.Id, reason);
        }
    }
    internal bool TryGetPlan(string id, out AbilityExecutionPlan plan) => _plans.TryGetValue(id, out plan!);
    internal bool TryGetBehaviour(string id, out SupportedBehaviour behaviour) => _behaviours.TryGetValue(id, out behaviour!);
    public bool IsSupported(string abilityId, out string reason)
    {
        if (_plans.TryGetValue(abilityId, out var plan))
        {
            if (plan.Definition.Costs.Count == 0) { reason = ""; return true; }
            reason = $"Ability '{abilityId}': player energy costs are not implemented.";
            return false;
        }
        reason = _unsupported.TryGetValue(abilityId, out var unsupported) ? unsupported : $"Unknown ability '{abilityId}'.";
        return false;
    }

    public IReadOnlyList<string> GetSupportDiagnostics(IEnumerable<ItemDefinition> items)
    {
        var diagnostics = new List<string>();
        foreach (var reason in _unsupported.Values) diagnostics.Add(reason);
        foreach (var item in items)
        {
            foreach (var ability in item.AbilityIds)
                if (!IsSupported(ability, out var reason)) diagnostics.Add($"Item '{item.Id}': {reason}");
            foreach (var grant in item.BehaviourGrants)
                diagnostics.Add($"Item '{item.Id}' -> behaviour '{grant.BehaviourId}': passive item behaviour grants ({grant.While}, {grant.Lifetime}) are not implemented.");
        }
        return diagnostics.AsReadOnly();
    }

}
