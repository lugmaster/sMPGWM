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
    private bool _prepared;
    internal void Prepare(GameplayCatalogues definitions)
    {
        if (_prepared) throw new InvalidOperationException("Abilities already prepared.");
        _prepared = true;
        foreach (var behaviour in definitions.Behaviours.All)
        {
            try { _behaviours.Add(behaviour.Id, AbilityPreparer.Compile(behaviour)); }
            catch (Exception error) when (error is ArgumentException or OverflowException)
            {
                throw new CatalogueLoadException(definitions.Behaviours.SourceFor(behaviour.Id)!,
                    $"Behaviour '{behaviour.Id}': {error.Message}", error);
            }
        }
        foreach (var ability in definitions.AbilityDefinitions.All)
        {
            var reason = AbilityPreparer.Prepare(definitions, ability, out var plan);
            if (reason != null)
                throw new CatalogueLoadException(SourceFor(ability.Id)!,
                    $"{reason} TargetingId '{ability.TargetingId}', EffectId '{ability.EffectId}'.");
            _plans.Add(ability.Id, plan!);
        }
    }
    internal bool TryGetPlan(string id, out AbilityExecutionPlan plan) => _plans.TryGetValue(id, out plan!);
    internal bool TryGetBehaviour(string id, out SupportedBehaviour behaviour) => _behaviours.TryGetValue(id, out behaviour!);
    public bool IsSupported(string abilityId, out string reason)
    {
        if (_plans.ContainsKey(abilityId)) { reason = ""; return true; }
        reason = $"Unknown ability '{abilityId}'.";
        return false;
    }

    public IReadOnlyList<string> GetSupportDiagnostics(IEnumerable<ItemDefinition> items)
    {
        var diagnostics = new List<string>();
        foreach (var item in items)
        {
            foreach (var ability in item.Abilities)
                if (!IsSupported(ability.AbilityId, out var reason)) diagnostics.Add($"Item '{item.Id}': {reason}");
            foreach (var grant in item.BehaviourGrants)
                diagnostics.Add($"Item '{item.Id}' -> behaviour '{grant.BehaviourId}': passive item behaviour grants ({grant.While}, {grant.Lifetime}) are not implemented.");
        }
        return diagnostics.AsReadOnly();
    }

}
