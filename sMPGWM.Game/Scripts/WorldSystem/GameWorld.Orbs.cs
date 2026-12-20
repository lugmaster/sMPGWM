using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    internal const int MaximumOrbs = 32;
    internal readonly List<DeployedOrb> Orbs = new(MaximumOrbs);
    internal event Action? OrbsChanged;

    private int ActiveOrb(long owner, int ability)
    {
        for (var i = 0; i < Orbs.Count; i++)
        {
            var orb = Orbs[i];
            if (orb.Active && orb.Owner == owner && orb.Ability == ability) return i;
        }
        return -1;
    }

    internal bool HasOrb(string casterId, long owner, int ability)
    {
        var index = ActiveOrb(owner, ability);
        return index >= 0 && Orbs[index].CasterId == casterId;
    }

    internal bool CanDeployOrb(long owner, int ability) => Orbs.Count < MaximumOrbs && ActiveOrb(owner, ability) < 0;

    internal void DeployOrb(DeployedOrb orb)
    {
        Orbs.Add(orb);
        AreaRevision++;
        OrbsChanged?.Invoke();
    }

    internal AbilityActivationResult DetonateOrb(AbilityRuntime runtime, string casterId, long owner, int ability, long tick)
    {
        var index = ActiveOrb(owner, ability);
        if (index < 0 || Orbs[index].CasterId != casterId || tick < Orbs[index].LaunchTick)
            return AbilityActivationResult.InvalidGameplayValues;
        Explode(runtime, index, tick);
        return AbilityActivationResult.Accepted;
    }

    internal void StepOrbs(AbilityRuntime runtime, long tick)
    {
        if (!AuthoritativeItems) return;
        for (var i = Orbs.Count - 1; i >= 0; i--)
        {
            var orb = Orbs[i];
            if (orb.Active)
            {
                var lifetime = SimulationTiming.MillisecondsToTicks(orb.Effect(runtime.GameplayCatalogues).DurationMs);
                if (tick - orb.LaunchTick >= lifetime) Explode(runtime, i, orb.LaunchTick + lifetime);
            }
            // A snapshot must convey the exact detonation tick even when both presses fell between network ticks.
            if (!Orbs[i].Active && tick - Orbs[i].DetonationTick >= SimulationTiming.StepsPerSecond)
            {
                Orbs.RemoveAt(i);
                AreaRevision++;
            }
        }
    }

    private void Explode(AbilityRuntime runtime, int index, long tick)
    {
        var orb = Orbs[index];
        var data = runtime.GameplayCatalogues;
        var ability = data.AbilityDefinitions.All[orb.Ability];
        var effect = orb.Effect(data);
        var profile = data.Targeting.GetById(effect.TargetingId);
        var radius = profile.Radius!.Value;
        var centre = orb.PositionAt(tick, effect);
        var targets = ability.AffectedTargets!.Value;
        Orbs[index] = orb with { DetonationTick = tick };
        AreaRevision++;
        if (!Entities.TryGetValue(orb.CasterId!, out var caster) ||
            !caster.ShipRuntime.StartDeferredCooldown(ability.Id, orb.Owner, tick))
            ItemStore.StartStoredCooldown(ability.Id, orb.Owner, tick);
        OrbsChanged?.Invoke();

        if (!data.AbilityDefinitions.TryGetBehaviour(effect.BehaviourId, out var behaviour)) return;
        foreach (var ship in Ships)
        {
            var target = ship.ShipRuntime;
            if (!targets.Allows(orb.Faction, target.FactionId, ship.EntityId == orb.CasterId) ||
                !AbilityRuntime.Eligible(target, profile) || ship.GlobalPosition.DistanceSquaredTo(centre) > radius * radius ||
                target.BehaviourRejection(behaviour) != null) continue;
            target.ShipEffectState.Runtime = runtime;
            if (target.ApplyBehaviour(behaviour, tick, runtime.NextIdentity(), out _, default, orb.CasterId, orb.Faction,
                targets, orb.SourceId, ability, data.Effects.GetIndexById(effect.Id) + 1))
                target.PublishChanges();
        }
    }
}
