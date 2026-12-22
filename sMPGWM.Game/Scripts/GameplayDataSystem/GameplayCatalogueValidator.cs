using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.GameplayDataSystem;

public static class GameplayCatalogueValidator
{
    private static T Reference<T>(DefinitionSet<T> registry, string id, string owner, string field)
        where T : GameplayDefinition => registry.TryGetById(id, out var definition) ? definition :
        throw new ArgumentException($"{owner}, {field}: unknown reference '{id}'.");

    public static void ValidateItems(GameplayCatalogues data, IReadOnlyList<ItemDefinition> items)
    {
        foreach (var item in items)
        {
            bool ValidateItem()
            {
                var owner = $"item '{item.Id}'";
                foreach (var entry in item.Abilities)
                {
                    var ability = Reference(data.AbilityDefinitions, entry.AbilityId, owner, "Abilities");
                    if (ability.Activation == ActivationKind.Hold &&
                        (item is not ShieldGeneratorItemDefinition || entry.CooldownMs != 0 || entry.Costs.Count != 0))
                        throw new ArgumentException($"{owner}, Abilities: '{ability.Id}' requires a shield generator with no cooldown or upfront cost.");
                    if (item is not ConsumableItemDefinition consumable) continue;
                    var target = data.Targeting.GetById(ability.TargetingId);
                    var effect = data.Effects.GetById(ability.EffectId);
                    if (target.Kind == TargetKind.Point || effect is TeleportEffect or CloakEffect ||
                        effect is ReviveEffect && consumable.Targets == TargetCategories.Self ||
                        item.CategoryId == "kit" && (target.LifeState != TargetLifeState.Alive || effect is LaunchProjectileEffect ||
                            ability.AffectedTargets.HasValue || consumable.Targets != TargetCategories.Self))
                        throw new ArgumentException($"{owner}, Abilities: '{ability.Id}' targeting '{target.Id}' with effect '{effect.Id}' is incompatible with category '{item.CategoryId}'.");
                    if (consumable.AffectedTargets.HasValue != ability.AffectedTargets.HasValue)
                        throw new ArgumentException($"{owner}, AffectedTargets: specify collateral categories only for area abilities ('{ability.Id}').");
                }
                foreach (var grant in item.BehaviourGrants) Reference(data.Behaviours, grant.BehaviourId, owner, "BehaviourGrants");
                if (item is WeaponItemDefinition weapon)
                    Reference(data.DamageSources, weapon.DamageSource, owner, nameof(weapon.DamageSource));

                return true;
            }
            if (data.Items.TryGetById(item.Id, out var registered) && ReferenceEquals(registered, item) &&
                data.Items.SourceFor(item.Id) is { } source)
                CatalogueParser.WithSource(source, ValidateItem);
            else
                ValidateItem();
        }
    }

    internal static void ValidateEnemies(GameplayCatalogues data)
    {
        CatalogueParser.WithSource(GameplayCatalogueLoader.EnemySource, () =>
        {
            foreach (var ship in data.Ships.All)
            {
                if (ship.Enemy is not { } enemy) continue;
                var owner = $"enemy '{ship.Id}'";
                Reference(data.DamageSources, enemy.Weapon.DamageSource, owner, "Weapon.DamageSource");
                if (enemy.Abilities.Count > ShipRuntime.MaxAbilityCooldowns)
                    throw new ArgumentException($"{owner}: too many Abilities.");
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var entry in enemy.Abilities)
                {
                    if (!ids.Add(entry.AbilityId))
                        throw new ArgumentException($"{owner}, Abilities: duplicate ability '{entry.AbilityId}'.");
                    if (!data.AbilityDefinitions.TryGetPlan(entry.AbilityId, out var plan) ||
                        plan.Targeting.Kind != TargetKind.Ship ||
                        (plan.Definition.Targets & (TargetCategories.Enemy | TargetCategories.Neutral)) != 0 ||
                        plan.Effect is TeleportEffect or CloakEffect or ShieldBlockEffect)
                        throw new ArgumentException($"{owner}, Abilities: unknown or unsupported ability '{entry.AbilityId}'.");
                    _ = entry.CooldownTicks;
                }

                ids.Clear();
                var stacks = 0;
                foreach (var drop in enemy.Drops)
                {
                    if (!ids.Add(drop.ItemId))
                        throw new ArgumentException($"{owner}, Drops: duplicate item '{drop.ItemId}'.");
                    var item = Reference(data.Items, drop.ItemId, owner, "Drops.ItemId");
                    if (item is not ResourceItemDefinition)
                        throw new ArgumentException($"{owner}, Drops: '{drop.ItemId}' must be a resource.");
                    var count = (drop.Quantity - 1) / item.StackLimit + 1;
                    if (count > WorldLootStore.MaxDrops - stacks)
                        throw new ArgumentException($"{owner}, Drops: exceeds world loot capacity.");
                    stacks += count;
                }
            }
            return true;
        });
    }

    internal static void Validate(GameplayCatalogues data)
    {
        var graph = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var areaNodes = new HashSet<string>(StringComparer.Ordinal);
        CatalogueLoadException? incompatibleChild = null;
        void CheckChild(CatalogueSource source, string owner, string id)
        {
            if (data.Effects.GetById(id) is LaunchProjectileEffect or CreateAreaEffect or DeployOrbEffect or TeleportEffect
                or ShieldBlockEffect or CloakEffect or ReviveEffect)
                incompatibleChild ??= new CatalogueLoadException(source,
                    $"{owner}: effect '{id}' requires a direct cast and cannot run as a nested or impact action.");
        }
        void Edge(string source, string destination)
        {
            if (!graph.TryGetValue(source, out var edges)) graph.Add(source, edges = new());
            edges.Add(destination);
        }
        void Conditions(IReadOnlyList<string> ids, string owner, string field)
        {
            foreach (var id in ids) Reference(data.Conditions, id, owner, field);
        }
        void Modifier(ModifierDefinition modifier, string owner)
        {
            var stat = Reference(data.Stats, modifier.StatId, owner, "Modifiers.StatId");
            if (modifier.ValueKind == ModifierValueKind.Maximum && !stat.IsResource)
                throw new ArgumentException($"{owner}, Modifiers.ValueKind: Maximum requires a resource pool ('{stat.Id}').");
        }
        foreach (var ability in data.AbilityDefinitions.All)
        {
            CatalogueParser.WithSource(new CatalogueSource("ability_definitions.yml", "ability_schema.yml", "AbilityDefinitions"), () =>
            {
                var owner = $"ability_definitions.yml: ability '{ability.Id}'";
                var target = Reference(data.Targeting, ability.TargetingId, owner, "TargetingId");
                if (target.Kind == TargetKind.Area || target.Radius != null)
                    throw new ArgumentException($"{owner}, TargetingId: selected-target ability cannot use an area profile.");
                Reference(data.Effects, ability.EffectId, owner, "EffectId");
                Conditions(ability.BlockedByConditions, owner, "BlockedByConditions");
                Edge("ability:" + ability.Id, "effect:" + ability.EffectId);
                return true;
            });
        }
        foreach (var projectile in data.Projectiles.All)
        {
            var source = data.Projectiles.SourceFor(projectile.Id)!;
            CatalogueParser.WithSource(source, () =>
            {
                var owner = $"projectile '{projectile.Id}'";
                foreach (var entry in projectile.Abilities)
                {
                    var ability = Reference(data.AbilityDefinitions, entry.AbilityId, owner, "Abilities");
                    var profile = data.Targeting.GetById(ability.TargetingId);
                    if (profile.Kind != TargetKind.Ship || profile.LifeState != TargetLifeState.Alive)
                        throw new ArgumentException($"{owner}: incompatible impact ability '{entry.AbilityId}' targeting '{profile.Id}'.");
                    CheckChild(source, $"{owner}, ability '{entry.AbilityId}'", ability.EffectId);
                    Edge("projectile:" + projectile.Id, "ability:" + ability.Id);
                }
                return true;
            });
        }
        foreach (var effect in data.Effects.All)
        {
            CatalogueParser.WithSource(new CatalogueSource("effect_definitions.yml", "effect_definition_schema.yml", "EffectDefinitions"), () =>
            {
                var owner = $"effect_definitions.yml: effect '{effect.Id}'";
                var node = "effect:" + effect.Id;
                void EffectReference(string id, string field)
                {
                    Reference(data.Effects, id, owner, field);
                    CheckChild(data.Effects.SourceFor(effect.Id)!, owner, id);
                    Edge(node, "effect:" + id);
                }
                BehaviourDefinition AreaBehaviour(string targetingId, string behaviourId, double durationMs)
                {
                    var profile = Reference(data.Targeting, targetingId, owner, "TargetingId");
                    var status = Reference(data.Behaviours, behaviourId, owner, "BehaviourId");
                    if (!TemporaryArea.IsValidRadius((float)profile.Radius.GetValueOrDefault()))
                        throw new ArgumentException($"{owner}, TargetingId '{profile.Id}': Radius must have a positive finite square at single precision.");
                    if (profile.Kind != TargetKind.Area || profile.LifeState != TargetLifeState.Alive)
                        throw new ArgumentException($"{owner}, TargetingId '{profile.Id}': expected an area targeting living ships.");
                    if (durationMs is <= 0 or > 3600000 || SimulationTiming.MillisecondsToTicks(durationMs) == 0)
                        throw new ArgumentException($"{owner}: invalid DurationMs.");
                    areaNodes.Add(node);
                    Edge(node, "behaviour:" + status.Id);
                    return status;
                }
                switch (effect)
                {
                    case ApplyBehaviourEffect apply:
                        if (Reference(data.Behaviours, apply.BehaviourId, owner, "BehaviourId").Lifetime.Kind != BehaviourLifetimeKind.Timed)
                            throw new ArgumentException($"{owner}: BehaviourId '{apply.BehaviourId}' requires a timed lifetime.");
                        Edge(node, "behaviour:" + apply.BehaviourId);
                        break;
                    case SequenceEffect sequence:
                        foreach (var id in sequence.EffectIds) EffectReference(id, "EffectIds");
                        break;
                    case SearchAreaEffect area:
                        var target = Reference(data.Targeting, area.TargetingId, owner, "TargetingId");
                        if (target.Radius is not > 0 || target.Kind != TargetKind.Area || target.LifeState != TargetLifeState.Alive)
                            throw new ArgumentException($"{owner}, TargetingId '{target.Id}': area search requires a radius and living ship targets.");
                        areaNodes.Add(node);
                        EffectReference(area.EffectId, "EffectId");
                        break;
                    case LaunchProjectileEffect projectile:
                        if (Reference(data.Projectiles, projectile.ProjectileId, owner, "ProjectileId").BlastRadius > 0)
                            areaNodes.Add(node);
                        if (Reference(data.WeaponPresentations, projectile.PresentationId, owner, "PresentationId").DeliveryType != WeaponDeliveryType.Projectile)
                            throw new ArgumentException($"{owner}: invalid projectile presentation.");
                        Edge(node, "projectile:" + projectile.ProjectileId);
                        break;
                    case CreateAreaEffect cloud:
                        var status = AreaBehaviour(cloud.TargetingId, cloud.BehaviourId, cloud.DurationMs);
                        if (status.Lifetime.Kind != BehaviourLifetimeKind.UntilRemoved || status.ContinuousDamage != null)
                            throw new ArgumentException($"{owner}: invalid area behaviour '{status.Id}'.");
                        break;
                    case DeployOrbEffect orb:
                        var burst = AreaBehaviour(orb.TargetingId, orb.BehaviourId, orb.DurationMs);
                        if (burst.Lifetime.Kind != BehaviourLifetimeKind.Timed)
                            throw new ArgumentException($"{owner}: BehaviourId '{burst.Id}' requires a timed lifetime.");
                        var speed = (float)orb.Speed;
                        if (speed <= 0 || speed * speed is not (> 0 and <= float.MaxValue))
                            throw new ArgumentException($"{owner}: Speed must have a positive finite square at single precision.");
                        break;
                    case RestoreResourceEffect restore:
                        if (!Reference(data.Stats, restore.StatId, owner, "StatId").IsResource ||
                            restore.StatId is not ("health" or "energy_storage" or "shield"))
                            throw new ArgumentException($"{owner}, StatId: cannot restore '{restore.StatId}'.");
                        Conditions(restore.BlockedByConditions, owner, "BlockedByConditions");
                        break;
                    case DealDamageEffect damage:
                        Reference(data.DamageSources, damage.DamageSourceId, owner, "DamageSourceId");
                        break;
                    case RemoveBehavioursEffect remove:
                        foreach (var id in remove.Selector.ClassificationIds) Reference(data.Classifications, id, owner, "Selector.ClassificationIds");
                        foreach (var id in remove.Selector.ModifiedStatIds) Reference(data.Stats, id, owner, "Selector.ModifiedStatIds");
                        break;
                }

                return true;
            });
        }
        var modifierTotals = new Dictionary<(string StatId, ModifierValueKind ValueKind, ModifierOperation Operation), double>();
        foreach (var behaviour in data.Behaviours.All)
        {
            CatalogueParser.WithSource(new CatalogueSource("behaviour_definitions.yml", "behaviour_schema.yml", "BehaviourDefinitions"), () =>
            {
                var owner = $"behaviour_definitions.yml: behaviour '{behaviour.Id}'";
                foreach (var id in behaviour.ClassificationIds) Reference(data.Classifications, id, owner, "ClassificationIds");
                Conditions(behaviour.GrantedConditions, owner, "GrantedConditions");
                Conditions(behaviour.GrantedConditionsAfterFirstTick, owner, "GrantedConditionsAfterFirstTick");
                Conditions(behaviour.BlockedByConditions, owner, "BlockedByConditions");
                if (behaviour.ContinuousDamage is { } damage)
                {
                    Reference(data.DamageSources, damage.DamageSourceId, owner, "ContinuousDamage.DamageSourceId");
                    SourceBehaviourPreparer.Prepare(behaviour);
                }
                modifierTotals.Clear();
                foreach (var modifier in behaviour.Modifiers)
                {
                    Modifier(modifier, owner);
                    var key = (modifier.StatId, modifier.ValueKind, modifier.Operation);
                    modifierTotals.TryGetValue(key, out var total);
                    total += modifier.Value;
                    if (!double.IsFinite(total))
                        throw new ArgumentException($"{owner}, Modifiers: sum overflows for '{modifier.StatId}' ({modifier.ValueKind}, {modifier.Operation}).");
                    modifierTotals[key] = total;
                }
                if (behaviour.PeriodicAccumulator is { } periodic)
                {
                    Modifier(periodic.Modifier, owner);
                    Conditions(periodic.BlockedByConditions, owner, "PeriodicAccumulator.BlockedByConditions");
                    if (behaviour.Lifetime.DurationMs is { } duration && periodic.IntervalMs >= duration)
                        throw new ArgumentException($"{owner}, PeriodicAccumulator.IntervalMs: no tick before expiration.");
                }
                void Hook(string? id, string field)
                {
                    if (id == null) return;
                    Reference(data.Effects, id, owner, field);
                    CheckChild(data.Behaviours.SourceFor(behaviour.Id)!, owner, id);
                    Edge("behaviour:" + behaviour.Id, "effect:" + id);
                }
                Hook(behaviour.OnApplyEffectId, "OnApplyEffectId");
                Hook(behaviour.OnExpireEffectId, "OnExpireEffectId");
                Hook(behaviour.OnRemove?.EffectId, "OnRemove.EffectId");
                if (behaviour.OnExpireEffectId != null && behaviour.Lifetime.Kind != BehaviourLifetimeKind.Timed)
                    throw new ArgumentException($"{owner}, OnExpireEffectId: requires a timed lifetime.");

                return true;
            });
        }
        var depths = new Dictionary<string, int>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        int Visit(string node, int depth)
        {
            if (depth > 32) throw new ArgumentException($"Gameplay dependency graph exceeds 32 levels at '{node}'.");
            if (depths.TryGetValue(node, out var remaining)) return remaining;
            if (!visiting.Add(node)) throw new ArgumentException($"Gameplay dependency cycle at '{node}' through {string.Join(" -> ", visiting)}.");
            if (graph.TryGetValue(node, out var edges))
                foreach (var edge in edges)
                {
                    remaining = Math.Max(remaining, 1 + Visit(edge, depth + 1));
                    // A projectile's impact abilities have independent area settings.
                    if (areaNodes.Contains(edge) && !node.StartsWith("projectile:", StringComparison.Ordinal))
                        areaNodes.Add(node);
                }
            visiting.Remove(node);
            if (remaining > 32) throw new ArgumentException($"Gameplay dependency graph exceeds 32 levels at '{node}'.");
            depths.Add(node, remaining);
            return remaining;
        }
        CatalogueParser.WithSource(new CatalogueSource("effect_definitions.yml", "effect_definition_schema.yml", "EffectDefinitions"), () =>
        {
            foreach (var node in graph.Keys) Visit(node, 0);
            if (incompatibleChild != null) throw incompatibleChild;
            return true;
        });
        foreach (var ability in data.AbilityDefinitions.All)
            if (areaNodes.Contains("ability:" + ability.Id) != ability.AffectedTargets.HasValue)
                throw new CatalogueLoadException(data.AbilityDefinitions.SourceFor(ability.Id)!,
                    $"Ability '{ability.Id}': AffectedTargets is required for area effects and forbidden for single-target effects.");
    }
}
