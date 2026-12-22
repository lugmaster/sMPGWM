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
    area_effects = set()

    def label(node):
        return f'{entities[node].document}: {node[0]} {node[1]}'

    def target_for(ability):
        return rows['targeting', ability['TargetingId']]

    def valid_radius(value):
        radius = c_float(value).value
        square = c_float(radius * radius).value
        return radius > 0 and square > 0 and math.isfinite(square)

    def has_blast(row):
        return 'ProjectileId' in row and rows['projectiles', row['ProjectileId']].get('BlastRadius', 0) > 0

    def check_affected(owner, row, is_area):
        if is_area != ('AffectedTargets' in row):
            errors.append(f"{owner}: AffectedTargets is {'required for area effects' if is_area else 'only valid for area effects'}")

    def check_targets(owner, action, targets):
        if action == 'Revive' and targets == ['Self']:
            errors.append(f'{owner}: Revive Targets must include a ship other than Self')
        if action in ('Cloak', 'ShieldBlock', 'Teleport') and targets != ['Self']:
            errors.append(f'{owner}: {action} requires Targets [Self]')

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
        if kind == 'projectiles':
            for field, supported in (('Collision', 'FirstTargetShipOrWorld'), ('ExpireWithoutImpact', 'Discard')):
                if row[field] != supported:
                    errors.append(f"{owner}: unsupported {field} {row[field]!r}, expected {supported}")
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
                if action == 'ShieldBlock' and (kind != 'items' or row['CategoryId'] != 'shield_generator'
                                                or entry['CooldownMs'] or entry['Costs']):
                    errors.append(f"{owner}: {skill} is incompatible with {row.get('CategoryId', kind)} "
                                  "unless it is a shield generator with no cooldown or upfront cost")
                if kind == 'items' and row['CategoryId'] in ('drone', 'kit'):
                    category = row['CategoryId']
                    if (target['Kind'] != 'Ship' or action in ('Teleport', 'Cloak')
                            or category == 'kit' and (target['LifeState'] != 'Alive' or action == 'LaunchProjectile'
                                                      or 'AffectedTargets' in ability)):
                        errors.append(f"{owner}: {skill} targeting {target['Id']} with effect {ability['EffectId']} "
                                      f"is incompatible with category {category}")
                    elif category == 'drone':
                        source = f'{owner}: drone ability {skill}'
                        check_targets(source, action, row['Targets'])
                        check_affected(source, row, 'AffectedTargets' in ability)
                if kind == 'projectiles':
                    dependencies.setdefault(node, []).append(('abilities', skill))
                    if target['Kind'] != 'Ship' or target['LifeState'] != 'Alive':
                        errors.append(f'{owner}: impact ability {skill} requires a living ship')
                if kind == 'enemies':
                    if (target['Kind'] != 'Ship' or set(ability['Targets']) - {'Self', 'Allied'}
                            or action in ('Teleport', 'Cloak')):
                        errors.append(f'{owner}: AI cannot select targets for {skill}')
            if kind == 'enemies' or (kind == 'items' and row['CategoryId'] in
                                     ('light_weapon', 'medium_weapon', 'heavy_weapon', 'turret')):
                weapon = row['Weapon'] if kind == 'enemies' else row
                check_affected(owner, weapon, has_blast(weapon))
                sprite = 'Projectile' if weapon['DeliveryType'] == 'Projectile' else 'Tracer'
                if sprite not in rows['weapon_presentations', weapon['PresentationId']]:
                    errors.append(f"{owner}: {weapon['PresentationId']} requires a {sprite} sprite")
                if kind == 'enemies':
                    for index, turret in enumerate(row.get('Turrets', [])):
                        if 'Tracer' not in rows['weapon_presentations', turret['PresentationId']]:
                            errors.append(f"{owner}: Turrets/{index}: {turret['PresentationId']} requires a Tracer sprite")
        elif kind == 'abilities':
            dependencies[node] = [('effects', row['EffectId'])]
            target = target_for(row)
            point = target['Kind'] == 'Point'
            targets = row['Targets']
            action = rows['effects', row['EffectId']]['Kind']
            if row['Activation'] != ('Hold' if action == 'ShieldBlock' else 'Instant'):
                errors.append(f"{owner}: incompatible activation for {action}")
            if (target['Kind'] == 'Area' or 'Radius' in target or point != (action in ('CreateArea', 'DeployOrb'))
                    or (point and not valid_radius(target.get('MaxRange', 0)))
                    or (target['LifeState'] == 'RevivableWreck') != (action == 'Revive')):
                errors.append(f"{owner}: {row['TargetingId']} is incompatible with {row['EffectId']}")
            check_targets(owner, action, targets)
            if point and (targets or not row.get('AffectedTargets')):
                errors.append(f'{owner}: point targeting requires empty Targets and nonempty AffectedTargets')
            elif not point and not targets:
                errors.append(f'{owner}: ship targeting requires nonempty Targets')
        elif kind == 'effects':
            action = row['Kind']
            if action in ('CreateArea', 'DeployOrb', 'SearchArea'):
                area_effects.add(node)
                target = target_for(row)
                if 'Radius' not in target or target['Kind'] != 'Area' or target['LifeState'] != 'Alive':
                    errors.append(f"{owner}: {row['TargetingId']} requires an area profile with a radius and living targets")
                elif action != 'SearchArea':
                    if not valid_radius(target['Radius']):
                        errors.append(f"{owner}: {row['TargetingId']} Radius must have a positive finite square at single precision")
                    if row['DurationMs'] * 60 / 1000 == 0:
                        errors.append(f"{owner}: DurationMs is too small for the simulation")
            if action in ('CreateArea', 'DeployOrb', 'ApplyBehaviour'):
                behaviour = rows['behaviours', row['BehaviourId']]
                dependencies[node] = [('behaviours', row['BehaviourId'])]
                if action in ('ApplyBehaviour', 'DeployOrb') and behaviour['Lifetime']['Kind'] != 'Timed':
                    errors.append(f"{owner}: {row['BehaviourId']} requires a timed lifetime")
                if action == 'CreateArea' and (behaviour['Lifetime']['Kind'] != 'UntilRemoved'
                                               or 'ContinuousDamage' in behaviour):
                    errors.append(f"{owner}: {row['BehaviourId']} requires UntilRemoved without ContinuousDamage")
            elif action == 'SearchArea':
                dependencies[node] = [('effects', row['EffectId'])]
            elif action == 'Sequence':
                dependencies[node] = [('effects', child) for child in row['EffectIds']]
            elif action == 'LaunchProjectile':
                dependencies[node] = [('projectiles', row['ProjectileId'])]
                if has_blast(row):
                    area_effects.add(node)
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
                if (row['Lifetime']['Kind'] != 'UntilRemoved' or row['OrdinaryRemoval']
                        or row.get('BlockedPolicy', 'Remove') != 'Remove' or any(row.get(field) for field in extra)):
                    errors.append(f'{owner}: continuous damage requires a source-bound, non-dispellable behaviour alone')
            if len(modifiers) + int('PeriodicAccumulator' in row) > 32:
                errors.append(f'{owner}: at most 32 modifiers including the periodic modifier')
            if row['Lifetime'].get('DurationMs', 0) > 3600000:
                errors.append(f'{owner}: excessive lifetime')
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
            # Impact abilities own their area rules independently of the projectile's blast.
            if node[0] != 'projectiles' and any(child in area_effects for child in dependencies.get(node, ())):
                area_effects.add(node)
            if node[0] == 'abilities':
                check_affected(label(node), rows[node], node in area_effects)
    except CycleError as error:
        errors.append('Dependency cycle through ' + ' -> '.join(label(node) for node in error.args[1]))
    direct = {'Cloak', 'ShieldBlock', 'Teleport', 'LaunchProjectile', 'CreateArea', 'DeployOrb', 'Revive'}
    for node, children in dependencies.items():
        if node[0] == 'abilities':
            continue
        for child in children:
            effect = ('effects', rows[child]['EffectId']) if child[0] == 'abilities' else child
            if effect[0] == 'effects' and rows[effect]['Kind'] in direct:
                errors.append(f'{label(node)}: {label(child)} requires a direct cast')
    return errors
