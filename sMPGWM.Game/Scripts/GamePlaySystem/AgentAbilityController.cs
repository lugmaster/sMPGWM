using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.GamePlaySystem;

public sealed class AgentAbilityController
{
    private readonly ShipController _ship;
    private readonly AbilitySet _abilities;
    private readonly AgentAbilityPolicy[] _policies;

    public AgentAbilityController(ShipController ship, AbilitySet abilities, IReadOnlyList<AgentAbilityPolicy> policies)
    {
        ArgumentNullException.ThrowIfNull(ship);
        ArgumentNullException.ThrowIfNull(policies);
        if (!ReferenceEquals(abilities, ship.Abilities))
            throw new ArgumentException("The ability set must belong to the controlled ship.", nameof(abilities));
        _ship = ship;
        _abilities = abilities;
        _policies = new AgentAbilityPolicy[policies.Count];
        for (var i = 0; i < policies.Count; i++) _policies[i] = policies[i];
    }

    public bool TrySupport(GameWorld world, AbilityRuntime runtime, long tick)
    {
        if (!world.AuthoritativeItems || _ship.Agent is not { } agent || _ship.ControllingPlayer != null ||
            !_ship.Runtime.IsAlive || !world.Entities.TryGetValue(_ship.EntityId, out var registered) ||
            !ReferenceEquals(registered, _ship)) return false;
        foreach (var policy in _policies)
        {
            if (!_abilities.TryGetSource(policy.AbilityId, out var source) ||
                !runtime.Definitions.Abilities.TryGetPlan(policy.AbilityId, out var plan)) continue;
            if (policy.TargetSelf && TryActivate(_ship, source, plan, runtime, tick)) return true;
            if (!policy.TargetCompanions || agent.SquadId == 0) continue;
            ShipController? companion = null;
            var nearest = float.PositiveInfinity;
            foreach (var candidate in world.Ships)
            {
                if (ReferenceEquals(candidate, _ship) || candidate.Agent?.SquadId != agent.SquadId ||
                    HasBehaviour(candidate.Runtime, plan.Behaviour.Definition.Id)) continue;
                var distance = _ship.GlobalPosition.DistanceSquaredTo(candidate.GlobalPosition);
                var context = new AbilityActivationContext(_ship.Runtime, candidate.Runtime, distance);
                if (AbilityEligibility.Rejection(plan.Definition, plan.Targeting, context) != null ||
                    distance > nearest || distance == nearest && companion != null &&
                    string.CompareOrdinal(candidate.EntityId, companion.EntityId) >= 0) continue;
                nearest = distance;
                companion = candidate;
            }
            if (companion != null && TryActivate(companion, source, plan, runtime, tick)) return true;
        }
        return false;
    }

    private bool TryActivate(ShipController target, AbilitySource source, AbilityExecutionPlan plan,
        AbilityRuntime runtime, long tick)
    {
        if (HasBehaviour(target.Runtime, plan.Behaviour.Definition.Id) ||
            !_abilities.IsAvailable(plan.Definition, source)) return false;
        var context = new AbilityActivationContext(_ship.Runtime, target.Runtime,
            _ship.GlobalPosition.DistanceSquaredTo(target.GlobalPosition));
        return runtime.Activate(plan.Definition.Id, context, tick) == AbilityActivationResult.Accepted;
    }

    private static bool HasBehaviour(ShipRuntime runtime, string id)
    {
        var behaviours = runtime.ActiveBehaviours;
        for (var i = 0; i < behaviours.Count; i++)
            if (behaviours[i].DefinitionId == id) return true;
        return false;
    }
}
