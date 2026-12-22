using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.AbilitySystem;

internal static class AbilityPreparer
{
    internal static string? Prepare(GameplayCatalogues definitions, AbilityDefinition ability, out AbilityExecutionPlan? plan)
    {
        plan = null;
        var path = $"Ability '{ability.Id}'";
        var stacking = ability.StackingPolicy;
        if (stacking.MaxStacks is < 1 or > ShipRuntime.MaxBehaviours)
            return path + ": invalid StackingPolicy.";
        var targeting = definitions.Targeting.GetById(ability.TargetingId);
        var effect = definitions.Effects.GetById(ability.EffectId);
        if (ability.Activation != (effect is ShieldBlockEffect ? ActivationKind.Hold : ActivationKind.Instant))
            return path + ": incompatible activation for this effect.";
        if ((targeting.LifeState == TargetLifeState.RevivableWreck) != (effect is ReviveEffect) ||
            effect is ReviveEffect && ability.Targets == TargetCategories.Self ||
            (targeting.Kind == TargetKind.Point) != (effect is CreateAreaEffect or DeployOrbEffect) ||
            (targeting.Kind == TargetKind.Point) != (ability.Targets == TargetCategories.None) ||
            targeting.Kind == TargetKind.Point && (!TemporaryArea.IsValidRadius((float)targeting.MaxRange.GetValueOrDefault()) ||
                ability.AffectedTargets is null or TargetCategories.None) ||
            effect is CloakEffect or ShieldBlockEffect or TeleportEffect && ability.Targets != TargetCategories.Self)
            return path + ": incompatible targeting profile.";
        SupportedBehaviour? behaviour = null;
        if (effect is ApplyBehaviourEffect apply &&
            (!definitions.AbilityDefinitions.TryGetBehaviour(apply.BehaviourId, out behaviour) || behaviour.DurationTicks == 0))
            return path + ": invalid timed behaviour.";
        plan = new(ability, targeting, behaviour, effect);
        return null;
    }

    internal static SupportedBehaviour Compile(BehaviourDefinition behaviour)
    {
        if (behaviour.ContinuousDamage != null) return SourceBehaviourPreparer.Prepare(behaviour);
        var count = behaviour.Modifiers.Count;
        var periodic = behaviour.PeriodicAccumulator;
        if (count + (periodic == null ? 0 : 1) > StatsController.MaximumModifiersPerSource ||
            periodic is { MaxPerTarget: <= 0 } or { IntervalMs: <= 0 } ||
            behaviour.Lifetime.DurationMs is <= 0 or > 3600000 || behaviour.FadeOutMs is < 0 or > 3600000)
            throw new System.ArgumentException($"Invalid limits on behaviour '{behaviour.Id}'.");
        var modifiers = new StatModifier[count];
        var limited = false;
        for (var i = 0; i < count; i++)
        {
            var modifier = behaviour.Modifiers[i];
            modifiers[i] = CompileModifier(modifier);
            limited |= modifier.MaxPerTarget.HasValue;
        }
        // Limited modifiers stay in definition order until their individual caps have been applied.
        if (!limited) StatsController.SortCompiledModifiers(modifiers);
        return new(behaviour, SimulationTiming.MillisecondsToTicks(behaviour.Lifetime.DurationMs ?? 0))
        {
            Modifiers = modifiers,
            HasModifierLimits = limited,
            Periodic = periodic == null ? null : CompileModifier(periodic.Modifier),
            Interval = SimulationTiming.MillisecondsToTicks(periodic?.IntervalMs ?? 0),
            FadeTicks = SimulationTiming.MillisecondsToTicks(behaviour.FadeOutMs)
        };
    }

    private static StatModifier CompileModifier(ModifierDefinition modifier)
    {
        var stat = modifier.StatId switch
        {
            "health" when modifier.ValueKind == ModifierValueKind.Maximum => ShipStat.HealthCapacity,
            "energy_storage" when modifier.ValueKind == ModifierValueKind.Maximum => ShipStat.EnergyStorage,
            "speed" => ShipStat.Speed,
            "afterburner_speed" => ShipStat.AfterBurnerSpeed,
            "mining_efficiency" => ShipStat.MiningEfficiency,
            "shield" when modifier.ValueKind == ModifierValueKind.Maximum => ShipStat.ShieldCapacity,
            "energy_production" when modifier.ValueKind == ModifierValueKind.Value => ShipStat.EnergyProduction,
            "weapon_damage" when modifier.ValueKind == ModifierValueKind.Value => ShipStat.WeaponDamage,
            "armor_penetration" when modifier.ValueKind == ModifierValueKind.Value &&
                modifier.Operation == ModifierOperation.AddFlat => ShipStat.WeaponArmorPenetration,
            "shield_damage" when modifier.ValueKind == ModifierValueKind.Value &&
                modifier.Operation == ModifierOperation.AddFlat => ShipStat.WeaponShieldDamage,
            "attack_speed" when modifier.ValueKind == ModifierValueKind.Value => ShipStat.WeaponAttackSpeed,
            "reload_duration" when modifier.ValueKind == ModifierValueKind.Value => ShipStat.WeaponReloadDuration,
            _ => throw new System.ArgumentException($"Unsupported modifier '{modifier.StatId}'.")
        };
        return new(stat, modifier.Operation switch
        {
            ModifierOperation.AddFlat => StatModifierOperation.Flat,
            ModifierOperation.AddBaselineFraction => StatModifierOperation.Increased,
            _ => throw new System.ArgumentException("Unsupported modifier operation.")
        }, modifier.Value);
    }
}
