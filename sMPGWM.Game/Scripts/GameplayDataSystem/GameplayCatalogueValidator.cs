using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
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
                foreach (var id in item.AbilityIds) Reference(data.AbilityDefinitions, id, owner, "AbilityIds");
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
                    throw new ArgumentException($"{owner}: too many AbilityIds.");
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var entry in enemy.Abilities)
                {
                    if (!ids.Add(entry.Ability))
                        throw new ArgumentException($"{owner}, AbilityIds: duplicate ability '{entry.Ability}'.");
                    if (!data.AbilityDefinitions.TryGetPlan(entry.Ability, out _))
                        throw new ArgumentException($"{owner}, AbilityIds: unknown or unsupported ability '{entry.Ability}'.");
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
                if (target.Radius != null) throw new ArgumentException($"{owner}, TargetingId: selected-target ability cannot use an area profile.");
                Reference(data.Effects, ability.EffectId, owner, "EffectId");
                Conditions(ability.BlockedByConditions, owner, "BlockedByConditions");
                foreach (var cost in ability.Costs)
                {
                    var stat = Reference(data.Stats, cost.StatId, owner, "Costs.StatId");
                    if (!stat.IsResource) throw new ArgumentException($"{owner}, Costs.StatId: requires a resource pool.");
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
                    Edge(node, "effect:" + id);
                }
                switch (effect)
                {
                    case ApplyBehaviourEffect apply:
                        Reference(data.Behaviours, apply.BehaviourId, owner, "BehaviourId");
                        Edge(node, "behaviour:" + apply.BehaviourId);
                        break;
                    case SequenceEffect sequence:
                        foreach (var id in sequence.EffectIds) EffectReference(id, "EffectIds");
                        break;
                    case SearchAreaEffect area:
                        var target = Reference(data.Targeting, area.TargetingId, owner, "TargetingId");
                        if (target.Radius == null) throw new ArgumentException($"{owner}, TargetingId: area search requires a radius.");
                        EffectReference(area.EffectId, "EffectId");
                        break;
                    case LaunchProjectileEffect projectile:
                        Reference(data.Projectiles, projectile.ProjectileId, owner, "ProjectileId");
                        EffectReference(projectile.ImpactEffectId, "ImpactEffectId");
                        break;
                    case RestoreResourceEffect restore:
                        if (!Reference(data.Stats, restore.StatId, owner, "StatId").IsResource)
                            throw new ArgumentException($"{owner}, StatId: restoration requires a resource pool.");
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
                else if (behaviour.Stacking.Scope == StackingScope.PerTargetDefinitionSource)
                    throw new ArgumentException($"{owner}: source-bound behaviours require ContinuousDamage.");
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
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        void Visit(string node, int depth)
        {
            if (visited.Contains(node)) return;
            if (depth > 256) throw new ArgumentException($"Gameplay dependency graph exceeds 256 levels at '{node}'.");
            if (!visiting.Add(node)) throw new ArgumentException($"effect_definitions.yml / behaviour_definitions.yml: dependency cycle at '{node}'.");
            if (graph.TryGetValue(node, out var edges))
                foreach (var edge in edges) Visit(edge, depth + 1);
            visiting.Remove(node);
            visited.Add(node);
        }
        CatalogueParser.WithSource(new CatalogueSource("effect_definitions.yml", "effect_definition_schema.yml", "EffectDefinitions"), () =>
        {
            foreach (var node in graph.Keys) Visit(node, 0);
            return true;
        });
    }
}
