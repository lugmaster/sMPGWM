using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.StatSystem;
namespace sMPGWM.Scripts.AbilitySystem;
internal static class AbilityPreparer
{
    internal static string? Prepare(GameplayCatalogues definitions, AbilityDefinition ability, out AbilityExecutionPlan? plan)
    {
        plan = null;
        var path = $"Ability '{ability.Id}'";
        if (ability.Activation != ActivationKind.Instant)
            return path + ": only instant activation is implemented.";
        foreach (var cost in ability.Costs)
            if (cost.StatId != "energy_storage")
                return path + ": unsupported resource cost.";
        var targeting = definitions.Targeting.GetById(ability.TargetingId);
        if (targeting.Relation is not (TargetRelation.Self or TargetRelation.SelfOrAlly or TargetRelation.AllyOther or TargetRelation.Hostile) ||
            targeting.MechanicalOnly || targeting.Radius != null)
            return path + $": targeting '{targeting.Id}' is not implemented.";
        var effect = definitions.Effects.GetById(ability.EffectId);
        if (effect is ReviveEffect && targeting.LifeState == TargetLifeState.RevivableWreck)
        {
            plan = new(ability, targeting, null, effect);
            return null;
        }
        if (targeting.LifeState != TargetLifeState.Alive)
            return path + ": effect requires a living target.";
        if (effect is CloakEffect or ShieldBlockEffect or TeleportEffect)
        {
            if (targeting.Relation != TargetRelation.Self || ability.Costs.Count != 1 || ability.CooldownMs <= 0 ||
                ability.CooldownMs > 3600000)
                return path + ": high-tech abilities require a self target, one energy cost and a cooldown.";
            plan = new(ability, targeting, null, effect);
            return null;
        }
        if (effect is RestoreResourceEffect { StatId: "health" })
        {
            plan = new(ability, targeting, null, effect);
            return null;
        }
        if (effect is not ApplyBehaviourEffect apply)
            return path + $": effect '{ability.EffectId}' is not implemented.";
        var behaviour = definitions.Behaviours.GetById(apply.BehaviourId);
        path += $": behaviour '{behaviour.Id}'";
        if (behaviour.Lifetime.Kind != BehaviourLifetimeKind.Timed ||
            behaviour.Lifetime.DurationMs is not { } duration || duration > 3600000 ||
            behaviour.Stacking.Policy != StackingPolicy.RefreshDuration || behaviour.Stacking.Scope != StackingScope.PerTargetDefinition)
            return path + ": lifetime or stacking policy is not implemented.";
        if (behaviour.OnApplyEffectId != null || behaviour.OnExpireEffectId != null || behaviour.OnRemove != null ||
            behaviour.PeriodicAccumulator != null || behaviour.ContinuousDamage != null || behaviour.GrantedConditionsAfterFirstTick.Count != 0 ||
            behaviour.BlockedPolicy is not (null or BlockedBehaviourPolicy.Remove))
            return path + ": hooks and periodic reactions are not implemented.";
        if (behaviour.GrantedConditions.Count != 0 || behaviour.DisabledCapabilities.Count != 0 || behaviour.Interrupts.Count != 0)
        {
            if (behaviour.GrantedConditions.Count != 1 || behaviour.GrantedConditions[0] != "disrupted" ||
                behaviour.DisabledCapabilities.Count != 4)
                return path + ": only the disruption capability profile is implemented.";
            foreach (var capability in System.Enum.GetValues<DisabledCapability>())
            {
                var found = false;
                foreach (var disabled in behaviour.DisabledCapabilities)
                    if (capability == disabled) found = true;
                if (!found) return path + ": incomplete disruption capability profile.";
            }
        }
        if (behaviour.LethalProtection != null &&
            (behaviour.Modifiers.Count != 0 || behaviour.GrantedConditions.Count != 0))
            return path + ": lethal protection with additional contributions is not implemented.";
        var flat = 0d; var fraction = 0d;
        var modifiers = new StatModifier[behaviour.Modifiers.Count];
        for (var i = 0; i < modifiers.Length; i++)
        {
            var modifier = behaviour.Modifiers[i];
            var stat = modifier.StatId switch
            {
                "shield" when modifier.ValueKind == ModifierValueKind.Maximum => ShipStat.ShieldCapacity,
                "energy_production" when modifier.ValueKind == ModifierValueKind.Value => ShipStat.EnergyProduction,
                "weapon_damage" when modifier.ValueKind == ModifierValueKind.Value => ShipStat.WeaponDamage,
                "armor_penetration" when modifier.ValueKind == ModifierValueKind.Value &&
                    modifier.Operation == ModifierOperation.AddFlat => ShipStat.WeaponArmorPenetration,
                "shield_damage" when modifier.ValueKind == ModifierValueKind.Value &&
                    modifier.Operation == ModifierOperation.AddFlat => ShipStat.WeaponShieldDamage,
                "attack_speed" when modifier.ValueKind == ModifierValueKind.Value => ShipStat.WeaponAttackSpeed,
                "reload_duration" when modifier.ValueKind == ModifierValueKind.Value => ShipStat.WeaponReloadDuration,
                _ => (ShipStat?)null
            };
            if (stat == null) return path + ": stat modifier is not implemented.";
            var operation = modifier.Operation switch
            {
                ModifierOperation.AddFlat => StatModifierOperation.Flat,
                ModifierOperation.AddBaselineFraction => StatModifierOperation.Increased,
                _ => (StatModifierOperation?)null
            };
            if (operation == null) return path + ": modifier operation is not implemented.";
            modifiers[i] = new(stat.Value, operation.Value, modifier.Value);
            if (stat == ShipStat.ShieldCapacity)
            {
                if (operation == StatModifierOperation.Flat) flat += modifier.Value;
                else fraction += modifier.Value;
            }
        }
        StatsController.SortCompiledModifiers(modifiers);
        plan = new(ability, targeting,
            new(behaviour, SimulationTiming.MillisecondsToTicks(duration), flat, fraction) { Modifiers = modifiers }, effect);
        return null;
    }
}
