"""Validate all authored game data, including domain rules beyond schema/reference checks.

Install tools/gameplay-validation-requirements.txt, then run this file from any directory.
"""
from pathlib import Path
import copy
import sys
import math

if __package__ in (None, ''):
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from tools.game_data_designer.catalog import describe_collections, describe_entities, value_at
from tools.game_data_designer.validation import validate_documents
from tools.game_data_designer.yaml_io import parse_yaml


ROOT = Path(__file__).resolve().parents[1] / 'sMPGWM.Game/assets/game_data'


def read_documents(directory):
    return {path.relative_to(directory).as_posix(): parse_yaml(path.read_bytes())
            for path in sorted(directory.rglob('*.yml'))}


def item_rows(documents):
    for collection in describe_collections(documents):
        if collection.kind == 'items':
            yield from value_at(documents[collection.document], collection.pointer)


def validate(documents, schemas):
    errors = validate_documents(documents, schemas)
    if 'mass_classes.yml' not in documents:
        errors.append('Missing mass_classes.yml')
    if errors:
        return errors
    indices = {}
    for entity in describe_entities(documents):
        indices.setdefault(entity.kind, {})[entity.key] = value_at(documents[entity.document], entity.pointer)

    for name, ship in indices['ships'].items():
        if not math.isfinite(ship['Health']) or ship['Health'] <= 0:
            errors.append(f'ships:{name}: health must be positive and finite')
        for field, value in {'Mass': ship['Mass'], **ship['StatModifiers']}.items():
            if not math.isfinite(value) or abs(value) > 3.4028234663852886e38:
                errors.append(f'ships:{name}: {field} must be a finite float-representable value')

    graph = {}

    def modifier(value, owner):
        pools = {'health', 'shield', 'energy_storage', 'oxygen', 'food', 'water'}
        if value['ValueKind'] == 'Maximum' and value['StatId'] not in pools:
            errors.append(f'{owner}: Maximum requires a resource pool')

    def edge(owner, kind, id):
        graph.setdefault(owner, []).append(f'{kind}:{id}')

    for id, ability in indices['abilities'].items():
        owner = f'abilities:{id}'
        if 'Radius' in indices['targeting'].get(ability['TargetingId'], {}):
            errors.append(f'{owner}: selected-target abilities cannot use an area profile')
        for cost in ability['Costs']:
            if cost['StatId'] not in {'health', 'shield', 'energy_storage', 'oxygen', 'food', 'water'}:
                errors.append(f'{owner}: ability cost requires a resource pool')

    for id, effect in indices['effects'].items():
        owner = f'effects:{id}'
        kind = effect['Kind']
        if kind == 'ApplyBehaviour':
            edge(owner, 'behaviours', effect['BehaviourId'])
        elif kind == 'Sequence':
            for child in effect['EffectIds']:
                edge(owner, 'effects', child)
        elif kind == 'SearchArea':
            if 'Radius' not in indices['targeting'].get(effect['TargetingId'], {}):
                errors.append(f'{owner}: area search requires a radius profile')
            edge(owner, 'effects', effect['EffectId'])
        elif kind == 'LaunchProjectile':
            edge(owner, 'effects', effect['ImpactEffectId'])
        elif kind == 'RestoreResource':
            if effect['StatId'] not in {'health', 'shield', 'energy_storage', 'oxygen', 'food', 'water'}:
                errors.append(f'{owner}: resource restoration requires a pool')

    for id, behaviour in indices['behaviours'].items():
        owner = f'behaviours:{id}'
        for value in behaviour.get('Modifiers', []):
            modifier(value, owner)
        if 'PeriodicAccumulator' in behaviour:
            periodic = behaviour['PeriodicAccumulator']
            modifier(periodic['Modifier'], owner)
            if behaviour['Lifetime']['Kind'] == 'Timed' and periodic['IntervalMs'] >= behaviour['Lifetime']['DurationMs']:
                errors.append(f'{owner}: no periodic tick can run before expiration')
        for key in ('OnApplyEffectId', 'OnExpireEffectId'):
            if key in behaviour:
                edge(owner, 'effects', behaviour[key])
        if 'OnRemove' in behaviour:
            edge(owner, 'effects', behaviour['OnRemove']['EffectId'])
        if behaviour.get('OnExpireEffectId') and behaviour['Lifetime']['Kind'] != 'Timed':
            errors.append(f'{owner}: expiration hook requires a timed lifetime')

    for id, recipe in indices['recipes'].items():
        owner = f'recipes:{id}'
        output_id = recipe['Output']['ItemId']
        output = indices['items'].get(output_id)
        if output is not None:
            if output['CategoryId'] == 'resource':
                errors.append(f'{owner}: resources cannot be crafted')
            if output['CategoryId'] != recipe['CategoryId']:
                errors.append(f'{owner}: CategoryId must match the output item category')
        ingredients = set()
        for component in recipe['RequiredComponents']:
            item_id = component['ItemId']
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
        ('missing recipe output', lambda d: d['crafting/crafting_recipe_definitions.yml']['CraftingRecipeDefinitions'][0].pop('Output')),
        ('unknown recipe output', lambda d: d['crafting/crafting_recipe_definitions.yml']['CraftingRecipeDefinitions'][0]['Output'].update(ItemId='missing')),
        ('zero recipe output quantity', lambda d: d['crafting/crafting_recipe_definitions.yml']['CraftingRecipeDefinitions'][0]['Output'].update(Quantity=0)),
        ('zero recipe ingredient quantity', lambda d: d['crafting/crafting_recipe_definitions.yml']['CraftingRecipeDefinitions'][0]['RequiredComponents'][0].update(Quantity=0)),
        ('fractional recipe quantity', lambda d: d['crafting/crafting_recipe_definitions.yml']['CraftingRecipeDefinitions'][0]['RequiredComponents'][0].update(Quantity=1.5)),
        ('empty recipe ingredients', lambda d: d['crafting/crafting_recipe_definitions.yml']['CraftingRecipeDefinitions'][0].update(RequiredComponents=[])),
        ('unknown recipe ingredient', lambda d: d['crafting/crafting_recipe_definitions.yml']['CraftingRecipeDefinitions'][0]['RequiredComponents'][0].update(ItemId='missing')),
        ('equipment recipe ingredient', lambda d: d['crafting/crafting_recipe_definitions.yml']['CraftingRecipeDefinitions'][0]['RequiredComponents'][0].update(ItemId='ion_thruster')),
        ('duplicate recipe ingredient', lambda d: d['crafting/crafting_recipe_definitions.yml']['CraftingRecipeDefinitions'][0]['RequiredComponents'].append(copy.deepcopy(d['crafting/crafting_recipe_definitions.yml']['CraftingRecipeDefinitions'][0]['RequiredComponents'][0]))),
        ('self-consuming recipe', lambda d: d['crafting/crafting_recipe_definitions.yml']['CraftingRecipeDefinitions'][0]['RequiredComponents'][0].update(ItemId=d['crafting/crafting_recipe_definitions.yml']['CraftingRecipeDefinitions'][0]['Output']['ItemId'])),
        ('resource recipe output', lambda d: d['crafting/crafting_recipe_definitions.yml']['CraftingRecipeDefinitions'][0].update(CategoryId='resource', Output={'ItemId': 'titanium_ore', 'Quantity': 1})),
        ('mismatched recipe category', lambda d: d['crafting/crafting_recipe_definitions.yml']['CraftingRecipeDefinitions'][0].update(CategoryId='product')),
        ('duplicate recipe ID', lambda d: d['crafting/crafting_recipe_definitions.yml']['CraftingRecipeDefinitions'].append(copy.deepcopy(d['crafting/crafting_recipe_definitions.yml']['CraftingRecipeDefinitions'][0]))),
        ('unknown ship presentation', lambda d: d['ship_definitions.yml']['Ships'][0].update(PresentationId='missing')),
        ('unknown enemy presentation', lambda d: d['enemies.yml']['Enemies'][0].update(PresentationId='missing')),
        ('unknown station presentation', lambda d: d['space_station_definitions.yml']['SpaceStations'][0].update(PresentationId='missing')),
        ('unknown ship explosion', lambda d: d['ship_presentations.yml']['ShipPresentations'][0].update(ExplosionId='missing')),
        ('unknown station explosion', lambda d: d['space_station_presentations.yml']['SpaceStationPresentations'][0].update(ExplosionId='missing')),
        ('unknown weapon explosion', lambda d: next(i for i in d['weapon_presentations.yml']['WeaponPresentations'] if i['Id']=='rocket_standard').update(ImpactExplosionId='missing')),
        ('unknown explosion sound', lambda d: d['explosion_definitions.yml']['ExplosionDefinitions'][0].update(SoundId='missing')),
        ('missing ship health', lambda d: d['ship_definitions.yml']['Ships'][0].pop('Health')),
        ('zero ship health', lambda d: d['ship_definitions.yml']['Ships'][0].update(Health=0)),
        ('negative ship health', lambda d: d['ship_definitions.yml']['Ships'][0].update(Health=-1)),
        ('infinite ship health', lambda d: d['ship_definitions.yml']['Ships'][0].update(Health=float('inf'))),
        ('NaN ship health', lambda d: d['ship_definitions.yml']['Ships'][0].update(Health=float('nan'))),
        ('invalid intrinsic mass', lambda d: d['ship_definitions.yml']['Ships'][0].update(Mass=-1)),
        ('missing mass classes', lambda d: d.pop('mass_classes.yml')),
        ('missing mass baseline', lambda d: d['mass_classes.yml']['MassClasses'][0].update(MinMass=1)),
        ('zero braking factor', lambda d: d['mass_classes.yml']['MassClasses'][0].update(BrakingFactor=0)),
        ('invalid acceleration factor', lambda d: d['mass_classes.yml']['MassClasses'][0].update(AccelerationFactor=1.1)),
        ('negative rotation factor', lambda d: d['mass_classes.yml']['MassClasses'][0].update(RotationFactor=-1)),
        ('infinite modifier', lambda d: d['ship_definitions.yml']['Ships'][0]['StatModifiers'].update(Speed=float('inf'))),
        ('zero recharge time', lambda d: next(i for i in item_rows(d) if i['CategoryId']=='shield_generator').update(RechargeTime=0)),
        ('negative downtime', lambda d: next(i for i in item_rows(d) if i['CategoryId']=='shield_generator').update(DownTime=-1)),
        ('missing item property', lambda d: d['items/engine.yml']['Items'][0].pop('Speed')),
        ('missing resource mass', lambda d: next(i for i in item_rows(d) if i['CategoryId']=='resource').pop('Mass')),
        ('missing consumable mass', lambda d: next(i for i in item_rows(d) if i['CategoryId']=='consumable').pop('Mass')),
        ('infinite item mass', lambda d: d['items/engine.yml']['Items'][0].update(Mass=float('inf'))),
        ('NaN item mass', lambda d: d['items/engine.yml']['Items'][0].update(Mass=float('nan'))),
        ('old item version', lambda d: d['items/engine.yml'].update(Version='3.8')),
        ('old category schema version', lambda d: d['items/item_category_definitions.yml'].update(SchemaVersion='3.0')),
        ('unknown weapon damage source', lambda d: next(i for i in item_rows(d) if i['Id']=='vulcan_mk1').update(DamageSource='missing')),
        ('missing hitscan range', lambda d: next(i for i in item_rows(d) if i['Id']=='plasma_mk1').pop('Range')),
        ('range on area projectile weapon', lambda d: next(i for i in item_rows(d) if i['Id']=='rocket_launcher_mk1').update(Range=1200)),
        ('range on direct projectile weapon', lambda d: next(i for i in item_rows(d) if i['Id']=='hercules_mk1').update(Range=800)),
        ('duplicate area damage', lambda d: next(i for i in item_rows(d) if i['Id']=='rocket_launcher_mk1').update(DamageSource='physical', Damage=120)),
        ('direct projectile missing damage', lambda d: next(i for i in item_rows(d) if i['Id']=='rocket_launcher_mk1').update(ProjectileId='heavy_canon_standard')),
        ('unknown area damage source', lambda d: next(i for i in d['projectile_definitions.yml']['ProjectileDefinitions'] if i['Id']=='rocket_mk1')['AreaDamage'].update(DamageSource='missing')),
        ('missing weapon supply', lambda d: next(i for i in item_rows(d) if i['Id']=='vulcan_mk1').pop('Supply')),
        ('missing ammunition capacity', lambda d: next(i for i in item_rows(d) if i['Id']=='vulcan_mk1')['Supply'].pop('AmmoCapacity')),
        ('missing energy cost', lambda d: next(i for i in item_rows(d) if i['Id']=='laser_mk1')['Supply'].pop('EnergyPerShot')),
        ('ammunition with energy cost', lambda d: next(i for i in item_rows(d) if i['Id']=='vulcan_mk1')['Supply'].update(EnergyPerShot=0)),
        ('energy with ammunition capacity', lambda d: next(i for i in item_rows(d) if i['Id']=='laser_mk1')['Supply'].update(AmmoCapacity=1)),
        ('energy with reload duration', lambda d: next(i for i in item_rows(d) if i['Id']=='laser_mk1')['Supply'].update(ReloadDuration=1)),
        ('unknown supply mode', lambda d: next(i for i in item_rows(d) if i['Id']=='laser_mk1')['Supply'].update(Mode='Unknown')),
        ('infinite energy cost', lambda d: next(i for i in item_rows(d) if i['Id']=='laser_mk1')['Supply'].update(EnergyPerShot=float('inf'))),
        ('NaN reload duration', lambda d: next(i for i in item_rows(d) if i['Id']=='vulcan_mk1')['Supply'].update(ReloadDuration=float('nan'))),
        ('unknown field', lambda d: d['ability_definitions.yml']['AbilityDefinitions'][0].update(Typo=True)),
        ('dangling reference', lambda d: d['ability_definitions.yml']['AbilityDefinitions'][0].update(EffectId='missing')),
        ('duplicate ID', lambda d: d['effect_definitions.yml']['EffectDefinitions'].append(copy.deepcopy(d['effect_definitions.yml']['EffectDefinitions'][0]))),
        ('wrong operation payload', lambda d: d['effect_definitions.yml']['EffectDefinitions'][0].update(Kind='DealDamage')),
        ('invalid percentage', lambda d: d['effect_definitions.yml']['EffectDefinitions'][1]['Amount'].update(Value=10)),
        ('wrong stat kind', lambda d: next(b for b in d['behaviour_definitions.yml']['BehaviourDefinitions'] if b['Id'] == 'infection')['Modifiers'][0].update(ValueKind='Maximum')),
        ('lifecycle cycle', lambda d: next(b for b in d['behaviour_definitions.yml']['BehaviourDefinitions'] if b['Id'] == 'infection').update(OnExpireEffectId='infection')),
        ('wrong area profile', lambda d: next(e for e in d['effect_definitions.yml']['EffectDefinitions'] if e['Kind']=='SearchArea').update(TargetingId='self')),
    ]
    for name, mutate in cases:
        bad = copy.deepcopy(documents)
        mutate(bad)
        if not validate(bad, schemas):
            raise AssertionError(f'Validator accepted {name}')
    print(f'{len(cases)} invalid-content checks rejected as expected.')
def main():
    documents = read_documents(ROOT / 'entities')
    schemas = read_documents(ROOT / 'schemas')
    errors = validate(documents, schemas)
    if errors:
        print('\n'.join(errors))
        return 1
    count = len(describe_entities(documents))
    print(f'Validated {count} definitions across {len(documents)} documents, references, and graph cycles.')
    negative_checks(documents, schemas)
    return 0


if __name__ == '__main__':
    sys.exit(main())
