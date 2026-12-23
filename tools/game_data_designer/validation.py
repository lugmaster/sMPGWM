"""Shared schema, reference and domain checks for the designer and command-line validator."""

import math
from ctypes import c_float
from functools import lru_cache
from graphlib import CycleError, TopologicalSorter
import json
import sys

from jsonschema import Draft7Validator, SchemaError, validators

from .catalog import (
    CATEGORY_DOCUMENT, ITEM_KINDS, celestial_types, describe_entities, describe_references, eligible_planet_types,
    ingredient_quality_kinds, schema_for_path, value_at,
)
from .ability_rules import ability_errors


_HULL_KINDS = ITEM_KINDS['items/hull.yml']


def _finite_number(checker, value):
    return (type(value) is int and abs(value) <= sys.float_info.max) or (type(value) is float and math.isfinite(value))


_VALIDATOR = validators.extend(Draft7Validator, type_checker=Draft7Validator.TYPE_CHECKER.redefine_many({
    'integer': lambda checker, value: type(value) is int,
    'number': _finite_number,
}))


@lru_cache(maxsize=64)
def schema_validator(schema_json: str):
    schema = json.loads(schema_json)
    Draft7Validator.check_schema(schema)
    return _VALIDATOR(schema)


def _location(path, document, pointer):
    location = '/'.join(str(part) for part in pointer)
    if len(pointer) >= 2 and isinstance(pointer[1], int):
        row = document[pointer[0]][pointer[1]]
        if isinstance(row, dict):
            owner = row.get('Id') or row.get('Name')
            if owner:
                return f'{path}:{location} ({owner})'
    return f'{path}:{location}'


def schema_errors(document, schema: dict, path: str) -> list[str]:
    validator = schema_validator(json.dumps(schema, sort_keys=True))
    errors = []
    for error in validator.iter_errors(document):
        location = _location(path, document, error.absolute_path)
        errors.append(f'{location}: {error.message}')
        if len(errors) >= 100:
            break
    return errors


def validate_documents(documents: dict, schemas: dict) -> list[str]:
    errors = []

    for path, schema in schemas.items():
        if not isinstance(schema, dict) or schema.get('Version') != '6.0':
            errors.append(f'{path}: schema Version must be 6.0')
            continue
        if schema.get('$schema', 'http://json-schema.org/draft-07/schema#') != 'http://json-schema.org/draft-07/schema#':
            errors.append(f'{path}: expected a draft-07 schema')
            continue
        try:
            schema_validator(json.dumps(schema, sort_keys=True, allow_nan=False))
        except SchemaError as error:
            errors.append(f'{path}: invalid schema: {error.message}')
        except (ValueError, TypeError) as error:
            errors.append(f'{path}: invalid schema: {error}')
        if len(errors) >= 100:
            return errors[:100]
    if errors:
        return errors

    def finite_values(value, path):
        if isinstance(value, float) and not math.isfinite(value):
            errors.append(f'{path}: numbers must be finite')
        elif isinstance(value, dict):
            for key, entry in value.items():
                finite_values(entry, f'{path}/{key}')
        elif isinstance(value, list):
            for index, entry in enumerate(value):
                finite_values(entry, f'{path}/{index}')

    for path, document in documents.items():
        finite_values(document, path)
        schema_path = schema_for_path(path)
        schema = schemas.get(schema_path)
        if schema is None:
            errors.append(f'{path}: missing schema {schema_path}')
        else:
            errors.extend(schema_errors(document, schema, path))
        if len(errors) >= 100:
            return errors[:100]
    if errors:
        return errors

    entities = {}
    for entity in describe_entities(documents):
        key = (entity.kind, entity.key)
        if key in entities:
            errors.append(f'{entity.document}: duplicate {entity.kind} identifier {entity.key!r}')
        entities[key] = entity
    if 'conditions.yml' in documents and ('conditions', 'enemyStandby') not in entities:
        errors.append('conditions.yml: missing required condition enemyStandby')
    types = celestial_types(documents)
    world_resources = []
    for reference in describe_references(documents):
        if reference.target_kind == 'celestial_types':
            if reference.target_key not in types:
                location = _location(reference.document, documents[reference.document], reference.pointer)
                errors.append(f'{location}: unknown celestial GameType {reference.target_key!r}')
            elif reference.document == 'worlds/universe.yml':
                size = reference.pointer[-1]
                if reference.target_key not in eligible_planet_types(documents, size):
                    errors.append(f'worlds/universe.yml: RequiredPlanets/{size}: {reference.target_key!r} requires '
                                  'a guaranteed system and an eligible planet in every universe size')
        elif (reference.target_kind, reference.target_key) not in entities:
            location = _location(reference.document, documents[reference.document], reference.pointer)
            errors.append(f'{location}: unknown {reference.target_kind} reference {reference.target_key!r}')
        elif reference.document.startswith('worlds/') and reference.target_kind == 'items':
            world_resources.append(reference)
        if len(errors) >= 100:
            break
    if not errors:
        items = {key: value_at(documents[entity.document], entity.pointer)
                 for (kind, key), entity in entities.items() if kind == 'items'}
        categories = {row['Id']: row for row in documents.get(CATEGORY_DOCUMENT, {}).get('Categories', [])}
        kinds = {key: categories[item['CategoryId']]['ItemKind'] for key, item in items.items()}
        errors.extend(_item_rules(entities, items, categories, kinds))
        if errors:
            return errors
        for reference in world_resources:
            if kinds[reference.target_key] != 'resource':
                location = _location(reference.document, documents[reference.document], reference.pointer)
                errors.append(f'{location}: requires a resource item, got {reference.target_key!r}')
        limits = {key: _stack_limit(item, _stack_limit(categories[item['CategoryId']])) for key, item in items.items()}
        errors.extend(_sprite_rules(documents))
        errors.extend(ability_errors(documents, entities, kinds))
        errors.extend(_enemy_rules(documents, kinds, limits))
        errors.extend(_spawning_rules(documents))
        errors.extend(_mass_class_rules(documents))
        errors.extend(_modifier_rules(documents, categories, limits))
        errors.extend(_equipment_rules(documents, entities, items, kinds))
        errors.extend(_inventory_rules(documents, kinds, limits))
        errors.extend(_crafting_rules(documents, items, kinds))
        errors.extend(_economy_rules(documents))
        errors.extend(_asteroid_rules(documents))
    return errors


def _item_rules(entities, items, categories, kinds):
    errors = []
    for key, item in items.items():
        path = entities['items', key].document
        kind = kinds[key]
        if kind not in ITEM_KINDS[path]:
            errors.append(f"{path}: {key}: CategoryId {item['CategoryId']} has incompatible ItemKind {kind}")
        elif kind == 'drone' and 'Targets' not in item:
            errors.append(f'{path}: {key}: drone requires Targets')
        elif kind == 'kit' and ('Targets' in item or 'AffectedTargets' in item):
            errors.append(f'{path}: {key}: kit cannot define Targets or AffectedTargets')
        if 'RuntimeSlots' in item and categories[item['RuntimeSlots']['CategoryId']]['ItemKind'] != 'psionic_runtime':
            errors.append(f'{path}: {key}: RuntimeSlots requires a psionic_runtime category')

    for key, category in categories.items():
        seen = set()
        for group in category.get('DropGroups', []):
            for member in group['Members']:
                item_id = member['ItemId']
                if item_id in seen:
                    errors.append(f'{CATEGORY_DOCUMENT}: {key}: duplicate DropGroups member {item_id}')
                if items[item_id]['CategoryId'] != key:
                    errors.append(f'{CATEGORY_DOCUMENT}: {key}: DropGroups member {item_id} belongs to another category')
                seen.add(item_id)
    return errors


def _asteroid_rules(documents):
    errors = []

    def check_range(owner, row, field):
        if row[field]['Min'] > row[field]['Max']:
            errors.append(f'{owner}: {field}.Min must not exceed Max')

    for row in documents.get('worlds/asteroids/asteroid_types.yml', {}).get('Types', []):
        owner = f"worlds/asteroids/asteroid_types.yml: {row['Id']}"
        check_range(owner, row, 'Hardness')
        check_range(owner, row, 'ResourceAmount')
    path = 'worlds/asteroids/asteroid_fields.yml'
    if path in documents:
        check_range(f'{path}: Generation', documents[path]['Generation'], 'SystemFieldCount')
        scales = {}
        for field in documents[path]['Fields']:
            owner = f"{path}: {field['Id']}"
            check_range(owner, field, 'AsteroidCount')
            scales[field['Id']] = field['ExtentScale']
            types = {family['TypeId'] for family in field['Families']}
            if 'plain' not in types or len(types) != len(field['Families']):
                errors.append(f'{owner}: Families requires distinct types including plain')
        if scales['open_space'] <= scales['in_system']:
            errors.append(f'{path}: open_space ExtentScale must exceed in_system ExtentScale')
    return errors


def _stack_limit(row, default=1):
    if 'CanStack' in row:
        return 2147483647 if row['CanStack'] else 1
    return row.get('StackLimit', default)


def _inventory_rules(documents, kinds, limits):
    errors = []
    quality_kinds = ingredient_quality_kinds(documents)
    for inventory in documents.get('loadouts/starting_inventories.yml', {}).get('StartingInventories', []):
        owner = f"loadouts/starting_inventories.yml: {inventory['Id']}"
        seen = set()
        stacks = 0
        for entry in inventory['Items']:
            key = entry['ItemId']
            if key in seen:
                errors.append(f'{owner}: duplicate ItemId {key}')
            seen.add(key)
            if kinds[key] == 'turret':
                errors.append(f'{owner}: mounted turrets cannot be placed in starting cargo')
            if 'QualityId' in entry and key not in quality_kinds:
                errors.append(f'{owner}: {key}: QualityId requires a shard or stardust')
            stacks += (entry['Quantity'] - 1) // limits[key] + 1
        if stacks > 4096:
            errors.append(f'{owner}: starting cargo exceeds 4096 stacks')
    return errors


def _crafting_rules(documents, items, kinds):
    errors = []
    recipes = documents.get('crafting/crafting_recipe_definitions.yml', {}).get('CraftingRecipeDefinitions', [])
    for recipe in recipes:
        owner = f"crafting/crafting_recipe_definitions.yml: {recipe['Id']}"
        if items[recipe['Output']['ItemId']]['CategoryId'] != recipe['CategoryId']:
            errors.append(f'{owner}: CategoryId must match the output item category')
        outputs = set()
        for output in (recipe['Output'], *recipe.get('AdditionalOutputs', [])):
            key = output['ItemId']
            if kinds[key] == 'turret':
                errors.append(f'{owner}: mounted turrets cannot be used in crafting')
            elif kinds[key] == 'resource':
                errors.append(f'{owner}: resources cannot be crafted')
            if key in outputs:
                errors.append(f'{owner}: duplicate output {key}')
            outputs.add(key)
        if recipe['ProductionTime'] * 60.0 >= 2 ** 63:
            errors.append(f'{owner}: ProductionTime exceeds the supported tick duration')
        ingredients = set()
        for component in recipe['RequiredComponents']:
            key = component['ItemId']
            if kinds[key] == 'turret':
                errors.append(f'{owner}: mounted turrets cannot be used in crafting')
            elif kinds[key] not in ('resource', 'material', 'product'):
                errors.append(f'{owner}: required component {key} must be a resource, material, or product')
            if key in ingredients:
                errors.append(f'{owner}: duplicate required component {key}')
            ingredients.add(key)
            if key in outputs:
                errors.append(f'{owner}: output item cannot be a required component')

    # Only single-output recipes participate in automatic crafting at each station.
    automatic = {row['Id']: row for row in recipes if not row.get('AdditionalOutputs')}
    for station in documents.get('space_station_definitions.yml', {}).get('SpaceStations', []):
        owner = f"space_station_definitions.yml: {station['Id']}"
        producers = {}
        dependencies = TopologicalSorter()
        for recipe_id in station['CraftingRecipeIds']:
            recipe = automatic.get(recipe_id)
            if recipe is None:
                continue
            output = recipe['Output']['ItemId']
            if output in producers:
                errors.append(f'{owner}: {producers[output]} and {recipe_id} both produce {output}')
                continue
            producers[output] = recipe_id
            dependencies.add(output, *(part['ItemId'] for part in recipe['RequiredComponents']))
        try:
            dependencies.prepare()
        except CycleError as error:
            errors.append(f"{owner}: crafting dependency cycle through {' -> '.join(error.args[1])}")
    return errors


def _economy_rules(documents):
    errors = []
    path = 'loadouts/station_loadout.yml'
    if path in documents:
        ids = {row['Id'] for row in documents[path]['StationLoadouts']}
        for key in ('basic', 'advanced', 'superior'):
            if key not in ids:
                errors.append(f'{path}: missing required station loadout {key}')
    policy = documents.get('trading_policy.yml')
    if policy and policy['TraderBuyBasisPoints'] > policy['TraderSellBasisPoints']:
        errors.append('trading_policy.yml: TraderBuyBasisPoints must not exceed TraderSellBasisPoints')
    return errors


def _equipment_rules(documents, entities, items, kinds):
    errors = []
    bonuses = {row['Id']: row['SetBonusPercent'] for row in
               documents.get('weapon_archetypes.yml', {}).get('WeaponArchetypes', [])}
    for path in ('items/light_weapon.yml', 'items/medium_weapon.yml'):
        for item in documents.get(path, {}).get('Items', []):
            if not math.isfinite(item['Damage'] * (1 + bonuses[item['Archetype']] / 100)):
                errors.append(f"{path}: {item['Id']}: damage with SetBonusPercent exceeds the numeric range")

    for category in documents.get(CATEGORY_DOCUMENT, {}).get('Categories', []):
        key, tab = category['Id'], category.get('TabCategoryId')
        if (category['ItemKind'] in ('drone', 'kit')) != (tab == 'consumable'):
            errors.append(f'items/item_category_definitions.yml: {key}: only drone and kit belong in consumable')
        if category['ItemKind'] == 'psionic_runtime' and (tab != 'runtimes' or category.get('CanStack') or 'StackLimit' in category):
            errors.append(f'items/item_category_definitions.yml: {key}: runtimes require the runtimes tab and cannot stack')

    for (kind, key), entity in entities.items():
        if kind not in ('stations', 'ships', 'enemies'):
            continue
        owner = value_at(documents[entity.document], entity.pointer)
        field = 'Turrets' if kind == 'enemies' else 'TurretIds'
        turrets = owner.get(field, [])
        if not turrets:
            continue
        profiles = 'space_station_presentations' if kind == 'stations' else 'ship_presentations'
        profile = entities[profiles, owner['PresentationId']]
        points = value_at(documents[profile.document], profile.pointer).get('TurretPoints', [])
        if len(turrets) != len(points):
            errors.append(f'{entity.document}: {key}: {field} must assign one turret per TurretPoint')
        if kind == 'enemies':
            continue
        for turret in turrets:
            if kinds[turret] != 'turret':
                errors.append(f'{entity.document}: {key}: {turret} is not a turret')

    slots = {'engine', 'shield_generator', 'reactor', 'battery', 'radar_scanner', 'tool_fixture'}
    special = {'tool_1': 'mining_lasers', 'tool_2': 'repairing_lasers',
               'hightech_slot_1': 'hightech_slot', 'hightech_slot_2': 'hightech_slot'}
    for loadout in documents.get('loadouts/loadouts.yml', {}).get('Loadouts', []):
        owner = f"loadouts/loadouts.yml: {loadout['Id']}"
        equipment = {entry['Slot']: items[entry['ItemId']] for entry in loadout['Equipment']}
        if len(equipment) != len(loadout['Equipment']):
            errors.append(f'{owner}: duplicate equipment slot')
        grants = {}
        for entry in loadout['Equipment']:
            item = items[entry['ItemId']]
            grants[entry['Slot']] = abilities = {a['AbilityId'] for a in item.get('Abilities', [])}
            runtime_slots = item.get('RuntimeSlots', {})
            runtime_ids = entry.get('RuntimeIds', [])
            if len(runtime_ids) > runtime_slots.get('Count', 0):
                errors.append(f"{owner}: {item['Id']} has too many RuntimeIds")
            for runtime_id in runtime_ids:
                if runtime_id is None:
                    continue
                runtime = items[runtime_id]
                if runtime['CategoryId'] != runtime_slots.get('CategoryId'):
                    errors.append(f"{owner}: {runtime_id} does not fit {item['Id']}")
                    continue
                skill = runtime['Abilities'][0]['AbilityId']
                if skill in abilities:
                    errors.append(f"{owner}: {item['Id']} duplicate ability {skill} from {runtime_id}")
                abilities.add(skill)
        first, second = equipment.get('hightech_slot_1'), equipment.get('hightech_slot_2')
        if first and second and first.get('Archetype') == second.get('Archetype'):
            errors.append(f"{owner}: duplicate high-tech module {first['Id']}")
        upgraded = any(item and item.get('HeavyWeaponUpgrade') for item in (first, second))
        for slot, item in equipment.items():
            kind = kinds[item['Id']]
            if slot == 'weapon_1':
                fits = kind in ('light_weapon', 'medium_weapon')
            elif slot == 'weapon_2':
                fits = kind == 'light_weapon' or upgraded and kind in ('medium_weapon', 'heavy_weapon')
            elif slot == 'hull':
                fits = kind in _HULL_KINDS
            else:
                fits = kind == (slot if slot in slots else special.get(slot))
            if not fits:
                errors.append(f"{owner}: {item['Id']} does not fit {slot}")
        for group in ('PrimaryWeapons', 'SecondaryWeapons'):
            weapons = []
            for slot in loadout[group]:
                if slot not in ('weapon_1', 'weapon_2') or slot not in equipment:
                    errors.append(f'{owner}: {group} references invalid weapon {slot}')
                else:
                    weapons.append(equipment[slot])
            if len(weapons) == 2 and (any(kinds[w['Id']] not in ('light_weapon', 'medium_weapon') for w in weapons)
                                     or weapons[0].get('Archetype') != weapons[1].get('Archetype')):
                errors.append(f'{owner}: {group} requires light or medium weapons with the same archetype')
        consumables = set()
        for selected in loadout['SelectedAbilities']:
            key, ability = selected['Key'], selected['AbilityId']
            if selected['Kind'] == 'Consumable':
                consumables.add(key)
                valid = kinds[key] in ('drone', 'kit') and ability == items[key]['Abilities'][0]['AbilityId']
            else:
                valid = ability in grants.get(key, ())
            if not valid:
                errors.append(f'{owner}: {ability} is unavailable from {key}')
        used = len(consumables) + sum(slot in equipment for slot in ('tool_1', 'tool_2'))
        if used > equipment.get('tool_fixture', {}).get('ToolSlots', 0):
            errors.append(f'{owner}: insufficient tool slots for {used} lasers and consumables')
    return errors


def _mass_class_rules(documents):
    seen = set()
    errors = []
    previous = -1
    for index, row in enumerate(documents.get('mass_classes.yml', {}).get('MassClasses', [])):
        owner = f"mass_classes.yml: {row['Id']}"
        if row['Id'] in seen:
            errors.append(f'{owner}: duplicate mass class Id')
        seen.add(row['Id'])
        minimum = c_float(row['MinMass']).value
        if index == 0 and row['MinMass'] != 0:
            errors.append(f'{owner}: first MinMass must be zero')
        if minimum <= previous:
            errors.append(f'{owner}: MinMass must increase at single precision')
        previous = minimum
        for field in ('RotationFactor', 'AccelerationFactor', 'BrakingFactor'):
            if c_float(row[field]).value <= 0:
                errors.append(f'{owner}: {field} must stay positive at single precision')
    return errors


def _usable_collider(coordinates):
    # Match the single-precision coordinates used by ShipPresentationDefinition.IsUsablePolygon.
    points = [(c_float(x).value, c_float(y).value) for x, y in coordinates]
    count = len(points)
    if len(set(points)) != count:
        return False

    def cross(a, b, c):
        return (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])

    def between(a, b, p):
        return (min(a[0], b[0]) <= p[0] <= max(a[0], b[0])
                and min(a[1], b[1]) <= p[1] <= max(a[1], b[1]))

    area = 0.0
    for i, a in enumerate(points):
        b = points[(i + 1) % count]
        area += a[0] * b[1] - b[0] * a[1]
        previous = points[i - 1]
        if cross(previous, a, b) == 0 and not between(previous, b, a):
            return False
        for j in range(i + 2, count):
            if i == 0 and j == count - 1:
                continue
            c, d = points[j], points[(j + 1) % count]
            abc, abd = cross(a, b, c), cross(a, b, d)
            cda, cdb = cross(c, d, a), cross(c, d, b)
            if (abc == 0 and between(a, b, c) or abd == 0 and between(a, b, d)
                    or cda == 0 and between(c, d, a) or cdb == 0 and between(c, d, b)
                    or abc * abd < 0 and cda * cdb < 0):
                return False
    return area != 0


def _sprite_rules(documents):
    errors = []

    def check_grid(sprite, owner):
        columns, rows = sprite['Columns'], sprite['Rows']
        if sprite['FrameCount'] > columns * rows:
            errors.append(f"{owner}: FrameCount exceeds the {columns}x{rows} grid")
        if 'Region' in sprite:
            _, _, width, height = sprite['Region']
            if width % columns or height % rows:
                errors.append(f"{owner}: Region must divide evenly into the {columns}x{rows} grid")

    for profile in documents.get('ship_presentations.yml', {}).get('ShipPresentations', []):
        if profile['ColliderType'] == 'provided' and not _usable_collider(profile['ColliderPoints']):
            errors.append(f"ship_presentations.yml: {profile['Id']}: ColliderPoints must form a simple, nonzero-area polygon")
    for explosion in documents.get('explosion_definitions.yml', {}).get('ExplosionDefinitions', []):
        check_grid(explosion, f"explosion_definitions.yml: {explosion['Id']}")
    for profile in documents.get('weapon_presentations.yml', {}).get('WeaponPresentations', []):
        for role in ('Muzzle', 'Tracer', 'Projectile', 'Impact'):
            if role in profile:
                check_grid(profile[role], f"weapon_presentations.yml: {profile['Id']}.{role}")
    return errors


def _enemy_rules(documents, kinds, limits):
    errors = []
    ship_names = {row['Name'] for row in documents.get('ship_definitions.yml', {}).get('Ships', [])}
    for enemy in documents.get('enemies.yml', {}).get('Enemies', []):
        owner = f"enemies.yml: {enemy['Name']}"
        if enemy['Name'] in ship_names:
            errors.append(f"{owner}: duplicate ship name in ship_definitions.yml")
        engage = c_float(enemy['engage_range']).value
        retreat = c_float(enemy['retreat_range']).value
        if engage <= 0:
            errors.append(f'{owner}: engage_range must stay positive at single precision')
        if retreat <= engage:
            errors.append(f'{owner}: retreat_range must exceed engage_range at single precision')
        seen = set()
        stacks = 0
        for drop in enemy['Drops']:
            item = drop['ItemId']
            if kinds[item] != 'resource':
                errors.append(f"{owner}: Drops requires a resource item, got {item}")
                continue
            if item in seen:
                errors.append(f"{owner}: duplicate drop ItemId {item}")
            seen.add(item)
            stacks += (drop['Quantity'] - 1) // limits[item] + 1
        if stacks > 16384:
            errors.append(f"{owner}: Drops exceeds 16384 loot stacks")
    return errors


def _spawning_rules(documents):
    errors = []
    for definition in documents.get('spawning_definition.yml', {}).get('SpawningDefinitions', []):
        owner = f"spawning_definition.yml: {definition['Id']}"
        if definition['MaxSpawned'] < len(definition['Spawnings']):
            errors.append(f"{owner}: MaxSpawned must be at least the number of spawning IDs")
        seen = set()
        for entry in definition['Spawnings']:
            key = entry['SpawningId']
            if key in seen:
                errors.append(f"{owner}: duplicate SpawningId {key}")
            seen.add(key)
            if entry['Count'] > entry['MaxSpawned']:
                errors.append(f"{owner}: {key}: Count must not exceed MaxSpawned")
    return errors


def _modifier_rules(documents, categories, limits):
    errors = []
    modifiers = {row['Id']: row for row in documents.get('modifier_definitions.yml', {}).get('ModifierDefinitions', [])}
    equipment_kinds = {'engine', *_HULL_KINDS, 'shield_generator', 'reactor', 'battery', 'radar_scanner',
                       'hightech_slot', 'tool_fixture', 'light_weapon', 'medium_weapon', 'heavy_weapon',
                       'mining_lasers', 'repairing_lasers'}
    for category in categories.values():
        if (category['ItemKind'] in equipment_kinds) != ('EquipmentCategoryId' in category):
            errors.append(f"items/item_category_definitions.yml: {category['Id']}: EquipmentCategoryId is required only for equipment categories")
    for path, document in documents.items():
        for item in document.get('Items', []):
            equipment = 'EquipmentCategoryId' in categories[item['CategoryId']]
            if equipment != ('Tier' in item):
                errors.append(f"{path}: {item['Id']}: Tier is required only for equipment items")
            if equipment and limits[item['Id']] > 1:
                errors.append(f"{path}: {item['Id']}: equipment cannot stack")
    for family, item_path, item_root, operation in (
            ('shard', 'items/shard_definitions.yml', 'ShardDefinitions', 'Flat'),
            ('stardust', 'items/stardust_definition.yml', 'StardustDefinitions', 'Increased')):
        quality_path = family + '_quality_definitions.yml'
        qualities = documents.get(quality_path, {}).get(family.title() + 'QualityDefinitions', [])
        required_tier = 0
        for quality in qualities:
            tiers = [entry['Tier'] for entry in quality['ModifierSlots']]
            if len(tiers) != len(set(tiers)):
                errors.append(f"{quality_path}: {quality['Id']}: duplicate modifier slot Tier")
            if sum(entry['Slots'] for entry in quality['ModifierSlots']) > 2147483647:
                errors.append(f"{quality_path}: {quality['Id']}: total modifier slots exceeds integer capacity")
            required_tier = max(required_tier, max(tiers, default=0))
        for item in documents.get(item_path, {}).get(item_root, []):
            for modifier_id in item['OfferedModifierIds']:
                modifier = modifiers[modifier_id]
                if modifier['Operation'] != operation:
                    errors.append(f"{item_path}: {item['Id']}: {modifier_id} must use {operation}")
                if len(modifier['TierValues']) < required_tier:
                    errors.append(f"{item_path}: {modifier_id}: TierValues does not cover quality tier {required_tier}")
    return errors
