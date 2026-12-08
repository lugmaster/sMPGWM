"""Validate the authored gameplay increment, not the Godot runtime.

Install tools/gameplay-validation-requirements.txt, then run this file from any directory.
"""
from pathlib import Path
import copy
import sys
import math # TEST-SUPPORT: DATA-VALIDATOR-V2-8 | Tests: tools/validate_gameplay_data.py

import yaml
from jsonschema import Draft7Validator


ROOT = Path(__file__).resolve().parents[1] / 'sMPGWM.Game/assets/game_data'
CATALOGUES = {
    'abilities': ('ability_definitions.yml', 'ability_schema.yml', 'AbilityDefinitions'),
    'behaviours': ('behaviour_definitions.yml', 'behaviour_schema.yml', 'BehaviourDefinitions'),
    'effects': ('effect_definitions.yml', 'effect_definition_schema.yml', 'EffectDefinitions'),
    'targeting': ('targeting_definitions.yml', 'targeting_schema.yml', 'TargetingDefinitions'),
    'projectiles': ('projectile_definitions.yml', 'projectile_schema.yml', 'ProjectileDefinitions'),
    'classifications': ('behaviour_classification_definitions.yml', 'behaviour_classification_schema.yml', 'BehaviourClassifications'),
    'stats': ('stat_definitions.yml', 'stat_definition_schema.yml', 'StatDefinitions'),
    'conditions': ('conditions.yml', 'condition_schema.yml', 'Conditions'),
    'categories': ('items/item_category_definitions.yml', 'items/item_category_schema.yml', 'Categories'),
    'items': ('ItemDefinitions.yml', 'items/item_schema.yml', 'Items'),
    'recipes': ('crafting/crafting_recipe_definitions.yml', 'crafting/crafting_recipe_definitions.schema.yml', 'CraftingRecipeDefinitions'),
    'ships': ('ship_definitions.yml', 'ship_schema.yml', 'Ships'), # TEST-SUPPORT: DATA-VALIDATOR-V2-26 | Tests: tools/validate_gameplay_data.py
    'damage': ('damage_sources.yml', 'damage_source_schema.yml', 'DamageSources'),
}


class UniqueKeyLoader(yaml.SafeLoader):
    pass


def mapping(loader, node, deep=False):
    result = {}
    for key_node, value_node in node.value:
        key = loader.construct_object(key_node, deep=deep)
        if key in result:
            raise ValueError(f'Duplicate YAML key: {key}')
        result[key] = loader.construct_object(value_node, deep=deep)
    return result


UniqueKeyLoader.add_constructor(yaml.resolver.BaseResolver.DEFAULT_MAPPING_TAG, mapping)


def read(name):
    if name == 'ItemDefinitions.yml': # TEST-SUPPORT: ITEM-SPLIT-PY-001 | Tests: tools/validate_gameplay_data.py
        combined = None
        for category in ['engine', 'hull', 'shield_generator', 'reactor', 'light_weapon', 'medium_weapon', 'heavy_weapon', 'consumable', 'resources', 'materials', 'products', 'battery', 'weapon_fixture', 'radar_scanner', 'tool_fixture', 'mining_laser', 'repairing_laser']:
            filename = 'items/' + category + '.yml'
            part = read(filename)
            if combined is None:
                combined = {'Version': part['Version'], 'SchemaVersion': part['SchemaVersion'], 'Items': []}
            if part['Version'] != combined['Version']:
                raise ValueError(f'{filename}: item definition version mismatch')
            combined['Items'].extend(part['Items'])
        return combined
    document = yaml.load((ROOT / ('schemas' if 'schema' in name else 'entities') / name).read_text(encoding='utf-8'), Loader=UniqueKeyLoader) # TEST-SUPPORT: ITEM-SCHEMA-PY-001 | Tests: tools/validate_gameplay_data.py
    if name.startswith('items/') and not name.endswith('.schema.yml') and 'Items' in document: # TEST-SUPPORT: ITEM-SCHEMA-PY-002 | Tests: tools/validate_gameplay_data.py
        Draft7Validator(read(name.replace('.yml', '.schema.yml'))).validate(document) # TEST-SUPPORT: ITEM-SCHEMA-PY-003 | Tests: tools/validate_gameplay_data.py
    return document # TEST-SUPPORT: ITEM-SCHEMA-PY-004 | Tests: tools/validate_gameplay_data.py


def validate(documents, schemas):
    errors = []
    indices = {}
    for kind, (filename, _, key) in CATALOGUES.items():
        document = documents[kind]
        for error in Draft7Validator(schemas[kind]).iter_errors(document):
            errors.append(f'{filename}:{list(error.absolute_path)}: {error.message}')
        indices[kind] = {}
        for entry in document.get(key, []):
            id = entry.get('Name' if kind == 'ships' else 'Id') # TEST-SUPPORT: DATA-VALIDATOR-V2-61 | Tests: tools/validate_gameplay_data.py
            if id in indices[kind]:
                errors.append(f'{filename}: duplicate Id {id}')
            indices[kind][id] = entry
    if errors:
        return errors

    if documents['items']['Version'] != documents['categories']['Version']:
        errors.append('items: item and category definition versions must match')

    for name, ship in indices['ships'].items(): # TEST-SUPPORT: DATA-VALIDATOR-V2-68 | Tests: tools/validate_gameplay_data.py
        if not math.isfinite(ship['Health']) or ship['Health'] <= 0: # TEST-SUPPORT: SHIP-HEALTH-VALIDATOR-001 | Tests: tools/validate_gameplay_data.py
            errors.append(f'ships:{name}: health must be positive and finite') # TEST-SUPPORT: SHIP-HEALTH-VALIDATOR-002 | Tests: tools/validate_gameplay_data.py
        for field, value in {'Mass': ship['Mass'], **ship['StatModifiers']}.items(): # TEST-SUPPORT: DATA-VALIDATOR-V2-69 | Tests: tools/validate_gameplay_data.py
            if not math.isfinite(value) or abs(value) > 3.4028234663852886e38: # TEST-SUPPORT: DATA-VALIDATOR-V2-70 | Tests: tools/validate_gameplay_data.py
                errors.append(f'ships:{name}: {field} must be a finite float-representable value') # TEST-SUPPORT: DATA-VALIDATOR-V2-71 | Tests: tools/validate_gameplay_data.py

    damage_ids = set(indices['damage'])
    category_ids = set(indices['categories'])
    graph = {}

    def ref(kind, id, owner):
        if id not in indices[kind]:
            errors.append(f'{owner}: unknown {kind} reference {id}')

    def refs(kind, ids, owner):
        for id in ids:
            ref(kind, id, owner)

    def modifier(value, owner):
        ref('stats', value['StatId'], owner)
        pools = {'health', 'shield', 'energy_storage', 'oxygen', 'food', 'water'}
        if value['ValueKind'] == 'Maximum' and value['StatId'] not in pools:
            errors.append(f'{owner}: Maximum requires a resource pool')

    def edge(owner, kind, id):
        ref(kind, id, owner)
        graph.setdefault(owner, []).append(f'{kind}:{id}')

    def finite_numbers(fields, owner):
        for field, value in fields.items():
            if isinstance(value, bool) or not isinstance(value, (int, float)):
                continue
            try:
                finite = math.isfinite(value)
            except OverflowError:
                finite = False
            if not finite:
                errors.append(f'{owner}: {field} must be finite')


    for id, ability in indices['abilities'].items():
        owner = f'abilities:{id}'
        ref('targeting', ability['TargetingId'], owner)
        ref('effects', ability['EffectId'], owner)
        refs('conditions', ability['BlockedByConditions'], owner)
        if 'Radius' in indices['targeting'].get(ability['TargetingId'], {}):
            errors.append(f'{owner}: selected-target abilities cannot use an area profile')
        for cost in ability['Costs']:
            ref('stats', cost['StatId'], owner)
            if cost['StatId'] not in {'health', 'shield', 'energy_storage', 'oxygen', 'food', 'water'}:
                errors.append(f'{owner}: ability cost requires a resource pool')

    for id, effect in indices['effects'].items():
        owner = f'effects:{id}'
        kind = effect['Kind']
        refs('conditions', effect.get('BlockedByConditions', []), owner)
        if kind == 'ApplyBehaviour':
            edge(owner, 'behaviours', effect['BehaviourId'])
        elif kind == 'Sequence':
            for child in effect['EffectIds']:
                edge(owner, 'effects', child)
        elif kind == 'SearchArea':
            ref('targeting', effect['TargetingId'], owner)
            if 'Radius' not in indices['targeting'].get(effect['TargetingId'], {}):
                errors.append(f'{owner}: area search requires a radius profile')
            edge(owner, 'effects', effect['EffectId'])
        elif kind == 'LaunchProjectile':
            ref('projectiles', effect['ProjectileId'], owner)
            edge(owner, 'effects', effect['ImpactEffectId'])
        elif kind == 'RestoreResource':
            ref('stats', effect['StatId'], owner)
            if effect['StatId'] not in {'health', 'shield', 'energy_storage', 'oxygen', 'food', 'water'}:
                errors.append(f'{owner}: resource restoration requires a pool')
        elif kind == 'DealDamage' and effect['DamageSourceId'] not in damage_ids:
            errors.append(f'{owner}: unknown damage source')
        elif kind == 'RemoveBehaviours':
            refs('classifications', effect['Selector'].get('ClassificationIds', []), owner)
            refs('stats', effect['Selector'].get('ModifiedStatIds', []), owner)

    for id, behaviour in indices['behaviours'].items():
        owner = f'behaviours:{id}'
        refs('classifications', behaviour.get('ClassificationIds', []), owner)
        for key in ('GrantedConditions', 'GrantedConditionsAfterFirstTick', 'BlockedByConditions'):
            refs('conditions', behaviour.get(key, []), owner)
        for value in behaviour.get('Modifiers', []):
            modifier(value, owner)
        if 'PeriodicAccumulator' in behaviour:
            periodic = behaviour['PeriodicAccumulator']
            modifier(periodic['Modifier'], owner)
            refs('conditions', periodic['BlockedByConditions'], owner)
            if behaviour['Lifetime']['Kind'] == 'Timed' and periodic['IntervalMs'] >= behaviour['Lifetime']['DurationMs']:
                errors.append(f'{owner}: no periodic tick can run before expiration')
        for key in ('OnApplyEffectId', 'OnExpireEffectId'):
            if key in behaviour:
                edge(owner, 'effects', behaviour[key])
        if 'OnRemove' in behaviour:
            edge(owner, 'effects', behaviour['OnRemove']['EffectId'])
        if behaviour.get('OnExpireEffectId') and behaviour['Lifetime']['Kind'] != 'Timed':
            errors.append(f'{owner}: expiration hook requires a timed lifetime')

    for id, item in indices['items'].items():
        owner = f'items:{id}'
        if item['CategoryId'] not in category_ids:
            errors.append(f'{owner}: unknown item category')
        finite_numbers(item, owner)
        if 'DamageSource' in item and item['DamageSource'] not in damage_ids:
            errors.append(f'{owner}: unknown damage source')
        if 'Supply' in item:
            finite_numbers(item['Supply'], owner + '.Supply')
        refs('abilities', item.get('AbilityIds', []), owner)
        for grant in item.get('BehaviourGrants', []):
            ref('behaviours', grant['BehaviourId'], owner)

    for id, recipe in indices['recipes'].items():
        owner = f'recipes:{id}'
        output_id = recipe['Output']['ItemId']
        ref('items', output_id, owner + '.Output')
        ref('categories', recipe['CategoryId'], owner)
        output = indices['items'].get(output_id)
        if output is not None:
            if output['CategoryId'] == 'resource':
                errors.append(f'{owner}: resources cannot be crafted')
            if output['CategoryId'] != recipe['CategoryId']:
                errors.append(f'{owner}: CategoryId must match the output item category')
        ingredients = set()
        for component in recipe['RequiredComponents']:
            item_id = component['ItemId']
            ref('items', item_id, owner + '.RequiredComponents')
            ingredient = indices['items'].get(item_id)
            if ingredient is not None and ingredient['CategoryId'] not in {'resource', 'material', 'product'}:
                errors.append(f'{owner}: required component {item_id} must be a resource, material, or product')
            if item_id in ingredients:
                errors.append(f'{owner}: duplicate required component {item_id}')
            ingredients.add(item_id)
            if item_id == output_id:
                errors.append(f'{owner}: output item cannot be a required component')

    visiting, visited = set(), set()

    def visit(node):
        if node in visiting:
            errors.append(f'Effect/behaviour cycle at {node}')
            return
        if node in visited:
            return
        visiting.add(node)
        for child in graph.get(node, []):
            visit(child)
        visiting.remove(node)
        visited.add(node)

    for node in graph:
        visit(node)
    return errors


def negative_checks(documents, schemas):
    cases = [
        ('missing recipe output', lambda d: d['recipes']['CraftingRecipeDefinitions'][0].pop('Output')),
        ('unknown recipe output', lambda d: d['recipes']['CraftingRecipeDefinitions'][0]['Output'].update(ItemId='missing')),
        ('zero recipe output quantity', lambda d: d['recipes']['CraftingRecipeDefinitions'][0]['Output'].update(Quantity=0)),
        ('zero recipe ingredient quantity', lambda d: d['recipes']['CraftingRecipeDefinitions'][0]['RequiredComponents'][0].update(Quantity=0)),
        ('fractional recipe quantity', lambda d: d['recipes']['CraftingRecipeDefinitions'][0]['RequiredComponents'][0].update(Quantity=1.5)),
        ('empty recipe ingredients', lambda d: d['recipes']['CraftingRecipeDefinitions'][0].update(RequiredComponents=[])),
        ('unknown recipe ingredient', lambda d: d['recipes']['CraftingRecipeDefinitions'][0]['RequiredComponents'][0].update(ItemId='missing')),
        ('equipment recipe ingredient', lambda d: d['recipes']['CraftingRecipeDefinitions'][0]['RequiredComponents'][0].update(ItemId='ion_thruster')),
        ('duplicate recipe ingredient', lambda d: d['recipes']['CraftingRecipeDefinitions'][0]['RequiredComponents'].append(copy.deepcopy(d['recipes']['CraftingRecipeDefinitions'][0]['RequiredComponents'][0]))),
        ('self-consuming recipe', lambda d: d['recipes']['CraftingRecipeDefinitions'][0]['RequiredComponents'][0].update(ItemId=d['recipes']['CraftingRecipeDefinitions'][0]['Output']['ItemId'])),
        ('resource recipe output', lambda d: d['recipes']['CraftingRecipeDefinitions'][0].update(CategoryId='resource', Output={'ItemId': 'titanium_ore', 'Quantity': 1})),
        ('mismatched recipe category', lambda d: d['recipes']['CraftingRecipeDefinitions'][0].update(CategoryId='product')),
        ('duplicate recipe ID', lambda d: d['recipes']['CraftingRecipeDefinitions'].append(copy.deepcopy(d['recipes']['CraftingRecipeDefinitions'][0]))),
        ('missing ship health', lambda d: d['ships']['Ships'][0].pop('Health')), # TEST-SUPPORT: SHIP-HEALTH-VALIDATOR-003 | Tests: tools/validate_gameplay_data.py
        ('zero ship health', lambda d: d['ships']['Ships'][0].update(Health=0)), # TEST-SUPPORT: SHIP-HEALTH-VALIDATOR-004 | Tests: tools/validate_gameplay_data.py
        ('negative ship health', lambda d: d['ships']['Ships'][0].update(Health=-1)), # TEST-SUPPORT: SHIP-HEALTH-VALIDATOR-005 | Tests: tools/validate_gameplay_data.py
        ('infinite ship health', lambda d: d['ships']['Ships'][0].update(Health=float('inf'))), # TEST-SUPPORT: SHIP-HEALTH-VALIDATOR-006 | Tests: tools/validate_gameplay_data.py
        ('NaN ship health', lambda d: d['ships']['Ships'][0].update(Health=float('nan'))), # TEST-SUPPORT: SHIP-HEALTH-VALIDATOR-007 | Tests: tools/validate_gameplay_data.py
        ('legacy ship_stats', lambda d: d['ships']['Ships'][0].update(ship_stats={})), # TEST-SUPPORT: DATA-VALIDATOR-V2-202 | Tests: tools/validate_gameplay_data.py
        ('legacy ShieldCurrent', lambda d: d['ships']['Ships'][0]['StatModifiers'].update(ShieldCurrent=10)), # TEST-SUPPORT: DATA-VALIDATOR-V2-203 | Tests: tools/validate_gameplay_data.py
        ('invalid intrinsic mass', lambda d: d['ships']['Ships'][0].update(Mass=-1)), # TEST-SUPPORT: DATA-VALIDATOR-V2-204 | Tests: tools/validate_gameplay_data.py
        ('infinite modifier', lambda d: d['ships']['Ships'][0]['StatModifiers'].update(Speed=float('inf'))), # TEST-SUPPORT: DATA-VALIDATOR-V2-205 | Tests: tools/validate_gameplay_data.py
        ('zero recharge time', lambda d: next(i for i in d['items']['Items'] if i['CategoryId']=='shield_generator').update(RechargeTime=0)), # TEST-SUPPORT: DATA-VALIDATOR-V2-206 | Tests: tools/validate_gameplay_data.py
        ('negative downtime', lambda d: next(i for i in d['items']['Items'] if i['CategoryId']=='shield_generator').update(DownTime=-1)), # TEST-SUPPORT: DATA-VALIDATOR-V2-207 | Tests: tools/validate_gameplay_data.py
        ('legacy generator Shield', lambda d: next(i for i in d['items']['Items'] if i['CategoryId']=='shield_generator').update(Shield=100)), # TEST-SUPPORT: DATA-VALIDATOR-V2-208 | Tests: tools/validate_gameplay_data.py
        ('legacy reactor Energy', lambda d: next(i for i in d['items']['Items'] if i['CategoryId']=='reactor').update(Energy=100)), # TEST-SUPPORT: DATA-VALIDATOR-V2-209 | Tests: tools/validate_gameplay_data.py
        ('missing item property', lambda d: d['items']['Items'][0].pop('Speed')),
        ('missing resource mass', lambda d: next(i for i in d['items']['Items'] if i['CategoryId']=='resource').pop('Mass')),
        ('missing consumable mass', lambda d: next(i for i in d['items']['Items'] if i['CategoryId']=='consumable').pop('Mass')),
        ('infinite item mass', lambda d: d['items']['Items'][0].update(Mass=float('inf'))),
        ('NaN item mass', lambda d: d['items']['Items'][0].update(Mass=float('nan'))),
        ('legacy Values wrapper', lambda d: d['items']['Items'][0].update(Values={})),
        ('legacy category Values', lambda d: d['categories']['Categories'][0].update(Values='Mass')),
        ('old item version', lambda d: d['items'].update(Version='2.0.0')),
        ('mismatched category version', lambda d: d['categories'].update(Version='2.0.0')),
        ('unknown weapon damage source', lambda d: next(i for i in d['items']['Items'] if i['Id']=='vulcan_mk1').update(DamageSource='missing')),
        ('missing weapon supply', lambda d: next(i for i in d['items']['Items'] if i['Id']=='vulcan_mk1').pop('Supply')),
        ('missing ammunition capacity', lambda d: next(i for i in d['items']['Items'] if i['Id']=='vulcan_mk1')['Supply'].pop('AmmoCapacity')),
        ('missing energy cost', lambda d: next(i for i in d['items']['Items'] if i['Id']=='laser_mk1')['Supply'].pop('EnergyPerShot')),
        ('ammunition with energy cost', lambda d: next(i for i in d['items']['Items'] if i['Id']=='vulcan_mk1')['Supply'].update(EnergyPerShot=0)),
        ('energy with ammunition capacity', lambda d: next(i for i in d['items']['Items'] if i['Id']=='laser_mk1')['Supply'].update(AmmoCapacity=1)),
        ('energy with reload duration', lambda d: next(i for i in d['items']['Items'] if i['Id']=='laser_mk1')['Supply'].update(ReloadDuration=1)),
        ('unknown supply mode', lambda d: next(i for i in d['items']['Items'] if i['Id']=='laser_mk1')['Supply'].update(Mode='Unknown')),
        ('infinite energy cost', lambda d: next(i for i in d['items']['Items'] if i['Id']=='laser_mk1')['Supply'].update(EnergyPerShot=float('inf'))),
        ('NaN reload duration', lambda d: next(i for i in d['items']['Items'] if i['Id']=='vulcan_mk1')['Supply'].update(ReloadDuration=float('nan'))),
        ('unknown field', lambda d: d['abilities']['AbilityDefinitions'][0].update(Typo=True)),
        ('dangling reference', lambda d: d['abilities']['AbilityDefinitions'][0].update(EffectId='missing')),
        ('duplicate ID', lambda d: d['effects']['EffectDefinitions'].append(copy.deepcopy(d['effects']['EffectDefinitions'][0]))),
        ('wrong operation payload', lambda d: d['effects']['EffectDefinitions'][0].update(Kind='DealDamage')),
        ('invalid percentage', lambda d: d['effects']['EffectDefinitions'][1]['Amount'].update(Value=10)),
        ('wrong stat kind', lambda d: next(b for b in d['behaviours']['BehaviourDefinitions'] if b['Id'] == 'infection')['Modifiers'][0].update(ValueKind='Maximum')),
        ('lifecycle cycle', lambda d: next(b for b in d['behaviours']['BehaviourDefinitions'] if b['Id'] == 'infection').update(OnExpireEffectId='infection')),
        ('wrong area profile', lambda d: next(e for e in d['effects']['EffectDefinitions'] if e['Kind']=='SearchArea').update(TargetingId='self')),
    ]
    for name, mutate in cases:
        bad = copy.deepcopy(documents)
        mutate(bad)
        if not validate(bad, schemas):
            raise AssertionError(f'Validator accepted {name}')
    print(f'{len(cases)} invalid-content checks rejected as expected.')


def main():
    documents = {kind: read(paths[0]) for kind, paths in CATALOGUES.items()}
    schemas = {kind: read(paths[1]) for kind, paths in CATALOGUES.items()}
    for schema in schemas.values():
        Draft7Validator.check_schema(schema)
    errors = validate(documents, schemas)
    if errors:
        print('\n'.join(errors))
        return 1
    count = sum(len(documents[k][v[2]]) for k,v in CATALOGUES.items())
    print(f'Validated {count} definitions across {len(CATALOGUES)} catalogues, references, and graph cycles.')
    negative_checks(documents, schemas)
    return 0


if __name__ == '__main__':
    sys.exit(main())
