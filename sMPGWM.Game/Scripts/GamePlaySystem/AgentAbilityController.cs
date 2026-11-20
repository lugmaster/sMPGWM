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
    private readonly bool _supportAllSelected;

    public AgentAbilityController(ShipController ship)
        : this(ship, (ship ?? throw new ArgumentNullException(nameof(ship))).AbilitySet,
            Array.Empty<AgentAbilityPolicy>()) => _supportAllSelected = true;

    public AgentAbilityController(ShipController ship, AbilitySet abilities, IReadOnlyList<AgentAbilityPolicy> policies)
    {
        ArgumentNullException.ThrowIfNull(ship);
        ArgumentNullException.ThrowIfNull(policies);
        if (!ReferenceEquals(abilities, ship.AbilitySet))
            throw new ArgumentException("The ability set must belong to the controlled ship.", nameof(abilities));
        _ship = ship;
        _abilities = abilities;
        _policies = new AgentAbilityPolicy[policies.Count];
        for (var i = 0; i < policies.Count; i++) _policies[i] = policies[i];
    }

    public bool TrySupport(GameWorld world, AbilityRuntime runtime, long tick)
    {
        if (!world.AuthoritativeItems || _ship.Agent is not { } agent || _ship.ControllingPlayer != null ||
            !_ship.ShipRuntime.AbilityAdmissionAvailable || !_ship.ShipRuntime.IsAlive || !world.Entities.TryGetValue(_ship.EntityId, out var registered) ||
            !ReferenceEquals(registered, _ship)) return false;
        var selection = _ship.AbilitySelection.Entries;
        for (var index = 0; index < selection.Count; index++)
        {
            var selected = selection[index];
            if (!TryGetTargets(selected.AbilityId, out var targetSelf, out var targetCompanions) ||
                !_ship.AbilitySelection.TryGetSource(selected, out var source) ||
                !runtime.GameplayCatalogues.AbilityDefinitions.TryGetPlan(selected.AbilityId, out var plan) ||
                runtime.IsOnCooldown(_ship.ShipRuntime, plan.Definition.Id, tick) ||
                !_abilities.IsAvailable(plan.Definition, source) ||
                AbilityEligibility.CasterRejected(plan.Definition,
                    new AbilityActivationContext(_ship.ShipRuntime, _ship.ShipRuntime, 0), out _)) continue;
            if (targetSelf && TryActivate(_ship, source, plan, runtime, tick)) return true;
            if (!targetCompanions || agent.SquadId == 0) continue;
            ShipController? companion = null;
            var nearest = float.PositiveInfinity;
            foreach (var member in world.SquadMembershipIndex.GetMembers(agent.SquadId))
            {
                if (member.ControlledShip is not { } candidate || ReferenceEquals(candidate, _ship) ||
                    !ReferenceEquals(candidate.Agent, member) ||
                    !world.Entities.TryGetValue(candidate.EntityId, out var current) || !ReferenceEquals(current, candidate) ||
                    plan.Behaviour is { } behaviour && HasBehaviour(candidate.ShipRuntime, behaviour.Definition.Id)) continue;
                var distance = _ship.GlobalPosition.DistanceSquaredTo(candidate.GlobalPosition);
                var context = new AbilityActivationContext(_ship.ShipRuntime, candidate.ShipRuntime, distance);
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
        if (plan.Behaviour is { } behaviour && HasBehaviour(target.ShipRuntime, behaviour.Definition.Id)) return false;
        return _ship.RequestAbility(runtime, plan.Definition.Id, source, target, tick) == AbilityActivationResult.Accepted;
    }

    private bool TryGetTargets(string abilityId, out bool targetSelf, out bool targetCompanions)
    {
        targetSelf = _supportAllSelected;
        targetCompanions = _supportAllSelected;
        if (_supportAllSelected) return true;
        foreach (var policy in _policies)
        {
            if (policy.AbilityId != abilityId) continue;
            targetSelf = policy.TargetSelf;
            targetCompanions = policy.TargetCompanions;
            return true;
        }
        return false;
    }

    private static bool HasBehaviour(ShipRuntime runtime, string id)
    {
        var behaviours = runtime.ActiveBehaviours;
        for (var i = 0; i < behaviours.Count; i++)
            if (behaviours[i].DefinitionId == id) return true;
        return false;
    }
}
