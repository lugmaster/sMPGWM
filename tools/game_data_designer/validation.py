"""Shared schema, reference and domain checks for the designer and command-line validator."""

import math
from ctypes import c_float
from functools import lru_cache
import json
import sys

from jsonschema import Draft7Validator, SchemaError, validators

from .catalog import describe_entities, describe_references, ingredient_quality_kinds, schema_for_path, value_at
from .ability_rules import ability_errors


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
        if not isinstance(schema, dict) or schema.get('Version') != '4.0':
            errors.append(f'{path}: schema Version must be 4.0')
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
    for reference in describe_references(documents):
        if (reference.target_kind, reference.target_key) not in entities:
            location = _location(reference.document, documents[reference.document], reference.pointer)
            errors.append(f'{location}: unknown {reference.target_kind} reference {reference.target_key!r}')
        if len(errors) >= 100:
            break
    if not errors:
        errors.extend(_sprite_rules(documents))
        errors.extend(ability_errors(documents, entities))
        errors.extend(_enemy_rules(documents))
        errors.extend(_mass_class_rules(documents))
        errors.extend(_modifier_rules(documents))
        errors.extend(_equipment_rules(documents, entities))
    return errors


def _equipment_rules(documents, entities):
    errors = []
    items = {key: value_at(documents[entity.document], entity.pointer)
             for (kind, key), entity in entities.items() if kind == 'items'}
    for category in documents.get('items/item_category_definitions.yml', {}).get('Categories', []):
        key, tab = category['Id'], category.get('TabCategoryId')
        if (key in ('drone', 'kit')) != (tab == 'consumable'):
            errors.append(f'items/item_category_definitions.yml: {key}: only drone and kit belong in consumable')
        if key == 'psionic_runtime' and (tab != 'modules' or category.get('CanStack') or 'StackLimit' in category):
            errors.append(f'items/item_category_definitions.yml: {key}: runtimes require modules and cannot stack')

    for (kind, key), entity in entities.items():
        if kind not in ('stations', 'ships', 'enemies'):
            continue
        owner = value_at(documents[entity.document], entity.pointer)
        turrets = owner.get('TurretIds', [])
        if not turrets:
            continue
        profiles = 'space_station_presentations' if kind == 'stations' else 'ship_presentations'
        profile = entities[profiles, owner['PresentationId']]
        points = value_at(documents[profile.document], profile.pointer).get('TurretPoints', [])
        if len(turrets) != len(points):
            errors.append(f'{entity.document}: {key}: TurretIds must assign one turret per TurretPoint')
        for turret in turrets:
            if items[turret]['CategoryId'] != 'turret':
                errors.append(f'{entity.document}: {key}: {turret} is not a turret')
    for recipe in documents.get('crafting/crafting_recipe_definitions.yml', {}).get('CraftingRecipeDefinitions', []):
        for entry in [recipe['Output'], *recipe['RequiredComponents']]:
            if items[entry['ItemId']]['CategoryId'] == 'turret':
                errors.append(f"{recipe['Id']}: mounted turrets cannot be used in crafting")
    for inventory in documents.get('loadouts/starting_inventories.yml', {}).get('StartingInventories', []):
        for entry in inventory['Items']:
            if items[entry['ItemId']]['CategoryId'] == 'turret':
                errors.append(f"{inventory['Id']}: mounted turrets cannot be placed in starting cargo")

    slots = {'engine', 'hull', 'shield_generator', 'reactor', 'battery', 'radar_scanner', 'tool_fixture'}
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
        if first and first == second:
            errors.append(f"{owner}: duplicate high-tech module {first['Id']}")
        upgraded = any(item and item.get('HeavyWeaponUpgrade') for item in (first, second))
        for slot, item in equipment.items():
            category = item['CategoryId']
            if slot == 'weapon_1':
                fits = category in ('light_weapon', 'medium_weapon')
            elif slot == 'weapon_2':
                fits = category == 'light_weapon' or upgraded and category in ('medium_weapon', 'heavy_weapon')
            else:
                fits = category == (slot if slot in slots else special.get(slot))
            if not fits:
                errors.append(f"{owner}: {item['Id']} does not fit {slot}")
        for group in ('PrimaryWeapons', 'SecondaryWeapons'):
            for slot in loadout[group]:
                if slot not in ('weapon_1', 'weapon_2') or slot not in equipment:
                    errors.append(f'{owner}: {group} references invalid weapon {slot}')
        consumables = set()
        for selected in loadout['SelectedAbilities']:
            key, ability = selected['Key'], selected['AbilityId']
            if selected['Kind'] == 'Consumable':
                consumables.add(key)
                valid = items[key]['CategoryId'] in ('drone', 'kit') and ability == items[key]['Abilities'][0]['AbilityId']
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

    for explosion in documents.get('explosion_definitions.yml', {}).get('ExplosionDefinitions', []):
        check_grid(explosion, f"explosion_definitions.yml: {explosion['Id']}")
    for profile in documents.get('weapon_presentations.yml', {}).get('WeaponPresentations', []):
        for role in ('Muzzle', 'Tracer', 'Projectile', 'Impact'):
            if role in profile:
                check_grid(profile[role], f"weapon_presentations.yml: {profile['Id']}.{role}")
    return errors


def _enemy_rules(documents):
    def stack_limit(row, default):
        if 'CanStack' in row:
            return 2147483647 if row['CanStack'] else 1
        return row.get('StackLimit', default)

    errors = []
    ship_names = {row['Name'] for row in documents.get('ship_definitions.yml', {}).get('Ships', [])}
    categories = documents.get('items/item_category_definitions.yml', {}).get('Categories', [])
    default_limit = next((stack_limit(row, 1) for row in categories if row['Id'] == 'resource'), 1)
    limits = {row['Id']: stack_limit(row, default_limit)
              for row in documents.get('items/resources.yml', {}).get('Items', [])}
    for enemy in documents.get('enemies.yml', {}).get('Enemies', []):
        owner = f"enemies.yml: {enemy['Name']}"
        if enemy['Name'] in ship_names:
            errors.append(f"{owner}: duplicate ship name in ship_definitions.yml")
        seen = set()
        stacks = 0
        for drop in enemy['Drops']:
            item = drop['ItemId']
            if item not in limits:
                errors.append(f"{owner}: Drops requires a resource item, got {item}")
                continue
            if item in seen:
                errors.append(f"{owner}: duplicate drop ItemId {item}")
            seen.add(item)
            stacks += (drop['Quantity'] - 1) // limits[item] + 1
        if stacks > 16384:
            errors.append(f"{owner}: Drops exceeds 16384 loot stacks")
    return errors


def _modifier_rules(documents):
    errors = []
    quality_kinds = ingredient_quality_kinds(documents)
    for inventory in documents.get('loadouts/starting_inventories.yml', {}).get('StartingInventories', []):
        for item in inventory['Items']:
            if 'QualityId' in item and item['ItemId'] not in quality_kinds:
                errors.append(f"loadouts/starting_inventories.yml: {item['ItemId']}: QualityId requires a shard or stardust")
    modifiers = {row['Id']: row for row in documents.get('modifier_definitions.yml', {}).get('ModifierDefinitions', [])}
    categories = {row['Id']: row for row in documents.get('items/item_category_definitions.yml', {}).get('Categories', [])}
    equipment_category_ids = {'engine', 'hull', 'shield_generator', 'reactor', 'battery', 'radar_scanner',
                              'hightech_slot', 'tool_fixture', 'light_weapon', 'medium_weapon', 'heavy_weapon',
                              'mining_lasers', 'repairing_lasers'}
    for category in categories.values():
        if (category['Id'] in equipment_category_ids) != ('EquipmentCategoryId' in category):
            errors.append(f"items/item_category_definitions.yml: {category['Id']}: EquipmentCategoryId is required only for equipment categories")
    for path, document in documents.items():
        for item in document.get('Items', []):
            equipment = 'EquipmentCategoryId' in categories.get(item['CategoryId'], {})
            if equipment != ('Tier' in item):
                errors.append(f"{path}: {item['Id']}: Tier is required only for equipment items")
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
