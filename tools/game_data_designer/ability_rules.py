"""Check executable ability dependencies after schema and reference validation."""

import math
from ctypes import c_float
from graphlib import CycleError, TopologicalSorter

from .catalog import value_at


def ability_errors(documents, entities):
    rows = {node: value_at(documents[entity.document], entity.pointer)
            for node, entity in entities.items()}
    errors = []
    dependencies = {}

    def label(node):
        return f'{entities[node].document}: {node[0]} {node[1]}'

    def target_for(ability):
        return rows['targeting', ability['TargetingId']]

    def modifier(owner, value):
        pools = {'health', 'shield', 'energy_storage'}
        stats = {'speed', 'afterburner_speed', 'mining_efficiency', 'energy_production', 'weapon_damage',
                 'armor_penetration', 'shield_damage', 'attack_speed', 'reload_duration'}
        if value['StatId'] not in pools | stats or (value['StatId'] in ('armor_penetration', 'shield_damage')
                                                   and value['Operation'] != 'AddFlat'):
            errors.append(f"{owner}: unsupported {value['Operation']} modifier for {value['StatId']}")
        if (value['ValueKind'] == 'Maximum') != (value['StatId'] in pools):
            errors.append(f"{owner}: invalid ValueKind for {value['StatId']}")

    for node, row in rows.items():
        kind, _ = node
        owner = label(node)
        if kind in ('items', 'enemies', 'projectiles'):
            seen = set()
            for entry in row.get('Abilities', []):
                skill = entry['AbilityId']
                if skill in seen:
                    errors.append(f'{owner}: duplicate ability {skill}')
                seen.add(skill)
                if not math.isfinite(sum((cost['Amount'] for cost in entry['Costs']), 0.)):
                    errors.append(f'{owner}: {skill} energy cost overflows')
                ability = rows['abilities', skill]
                target = target_for(ability)
                action = rows['effects', ability['EffectId']]['Kind']
                if kind == 'items' and row['CategoryId'] in ('drone', 'kit'):
                    category = row['CategoryId']
                    if (target['Relation'] == 'Point' or action in ('Teleport', 'Cloak')
                            or category == 'drone' and action == 'ShieldBlock'
                            or category == 'kit' and (target['LifeState'] != 'Alive' or action == 'LaunchProjectile')):
                        errors.append(f"{owner}: {skill} targeting {target['Id']} with effect {ability['EffectId']} "
                                      f"is incompatible with category {category}")
                if kind == 'projectiles':
                    dependencies.setdefault(node, []).append(('abilities', skill))
                    if target['Relation'] != 'Hostile' or target['LifeState'] != 'Alive':
                        errors.append(f'{owner}: impact ability {skill} requires a living hostile ship')
                if kind == 'enemies':
                    if target['Relation'] not in ('Self', 'SelfOrAlly', 'AllyOther') or action in ('Teleport', 'Cloak'):
                        errors.append(f'{owner}: AI cannot select targets for {skill}')
            if 'ProjectileId' in row and 'Projectile' not in rows['weapon_presentations', row['PresentationId']]:
                errors.append(f"{owner}: {row['PresentationId']} requires a Projectile sprite")
        elif kind == 'abilities':
            dependencies[node] = [('effects', row['EffectId'])]
            target = target_for(row)
            relation = target['Relation']
            action = rows['effects', row['EffectId']]['Kind']
            if ('Radius' in target or (relation == 'Point') != (action == 'CreateArea')
                    or (relation == 'Point' and 'MaxRange' not in target)
                    or (target['LifeState'] == 'RevivableWreck') != (action == 'Revive')
                    or (action == 'Revive' and relation != 'AllyOther')
                    or (action == 'LaunchProjectile' and relation != 'Hostile')
                    or (action in ('Cloak', 'ShieldBlock', 'Teleport') and relation != 'Self')):
                errors.append(f"{owner}: {row['TargetingId']} is incompatible with {row['EffectId']}")
        elif kind == 'effects':
            action = row['Kind']
            if action in ('CreateArea', 'SearchArea'):
                target = target_for(row)
                if 'Radius' not in target or target['Relation'] != 'Hostile' or target['LifeState'] != 'Alive':
                    errors.append(f"{owner}: {row['TargetingId']} requires a radius and living hostile ship targets")
                elif action == 'CreateArea':
                    radius = c_float(target['Radius']).value
                    if radius <= 0 or not math.isfinite(c_float(radius * radius).value):
                        errors.append(f"{owner}: {row['TargetingId']} Radius must be positive with a finite square at single precision")
            if action in ('CreateArea', 'ApplyBehaviour'):
                behaviour = rows['behaviours', row['BehaviourId']]
                dependencies[node] = [('behaviours', row['BehaviourId'])]
                if action == 'ApplyBehaviour' and behaviour['Lifetime']['Kind'] != 'Timed':
                    errors.append(f"{owner}: {row['BehaviourId']} requires a timed lifetime")
                if action == 'CreateArea' and (behaviour['Lifetime']['Kind'] != 'UntilRemoved'
                                               or 'ContinuousDamage' in behaviour
                                               or behaviour['Stacking'].get('MaxStacks') != 1
                                               or behaviour['Stacking']['Scope'] != 'PerTargetDefinition'):
                    errors.append(f"{owner}: {row['BehaviourId']} requires one shared, area-controlled stack")
            elif action == 'SearchArea':
                dependencies[node] = [('effects', row['EffectId'])]
            elif action == 'Sequence':
                dependencies[node] = [('effects', child) for child in row['EffectIds']]
            elif action == 'LaunchProjectile':
                dependencies[node] = [('projectiles', row['ProjectileId'])]
                if 'Projectile' not in rows['weapon_presentations', row['PresentationId']]:
                    errors.append(f"{owner}: {row['PresentationId']} requires a Projectile sprite")
            elif action == 'RestoreResource' and row['StatId'] not in ('health', 'shield', 'energy_storage'):
                errors.append(f"{owner}: cannot restore {row['StatId']}")
        elif kind == 'behaviours':
            modifiers = row.get('Modifiers', [])
            if 'ContinuousDamage' in row:
                extra = ('Modifiers', 'GrantedConditions', 'GrantedConditionsAfterFirstTick', 'DisabledCapabilities',
                         'Interrupts', 'OnApplyEffectId', 'OnExpireEffectId', 'OnRemove', 'LethalProtection',
                         'PeriodicAccumulator')
                if (row['Lifetime']['Kind'] != 'UntilRemoved' or row['Stacking']['Policy'] != 'Discard'
                        or row['Stacking']['Scope'] != 'PerTargetDefinitionSource' or row['OrdinaryRemoval']
                        or row.get('BlockedPolicy', 'Remove') != 'Remove' or any(row.get(field) for field in extra)):
                    errors.append(f'{owner}: continuous damage requires a source-bound, non-dispellable behaviour alone')
            elif row['Stacking']['Scope'] == 'PerTargetDefinitionSource':
                errors.append(f'{owner}: source-bound behaviours require continuous damage')
            if len(modifiers) + int('PeriodicAccumulator' in row) > 32:
                errors.append(f'{owner}: at most 32 modifiers including the periodic modifier')
            if row['Stacking'].get('MaxStacks', 1) > 64 or row['Lifetime'].get('DurationMs', 0) > 3600000:
                errors.append(f'{owner}: too many stacks or excessive lifetime')
            totals = {}
            for value in modifiers:
                modifier(owner, value)
                key = (value['StatId'], value['ValueKind'], value['Operation'])
                totals[key] = totals.get(key, 0.) + value['Value']
                if not math.isfinite(totals[key]):
                    errors.append(f"{owner}: modifier sum overflows for {value['StatId']}")
            if 'PeriodicAccumulator' in row:
                periodic = row['PeriodicAccumulator']
                modifier(owner, periodic['Modifier'])
                if periodic['IntervalMs'] >= row['Lifetime'].get('DurationMs', math.inf):
                    errors.append(f'{owner}: no periodic tick can run before expiration')
            for hook in (row.get('OnApplyEffectId'), row.get('OnExpireEffectId'),
                         row.get('OnRemove', {}).get('EffectId')):
                if hook:
                    dependencies.setdefault(node, []).append(('effects', hook))
            if row.get('OnExpireEffectId') and row['Lifetime']['Kind'] != 'Timed':
                errors.append(f'{owner}: expiration hook requires a timed lifetime')

    try:
        depth = {}
        for node in TopologicalSorter(dependencies).static_order():
            depth[node] = 1 + max((depth[child] for child in dependencies.get(node, ())), default=-1)
            if depth[node] > 32:
                errors.append(f'{label(node)}: gameplay dependency graph exceeds 32 levels')
                break
    except CycleError as error:
        errors.append('Dependency cycle through ' + ' -> '.join(label(node) for node in error.args[1]))
    direct = {'Cloak', 'ShieldBlock', 'Teleport', 'LaunchProjectile', 'CreateArea', 'Revive'}
    for node, children in dependencies.items():
        if node[0] == 'abilities':
            continue
        for child in children:
            effect = ('effects', rows[child]['EffectId']) if child[0] == 'abilities' else child
            if effect[0] == 'effects' and rows[effect]['Kind'] in direct:
                errors.append(f'{label(node)}: {label(child)} requires a direct cast')
    return errors
