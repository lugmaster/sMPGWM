"""Explicit identities and references for the bundled game-data formats."""

from .collection import Collection
from .entity import Entity
from .reference import Reference


CATEGORY_DOCUMENT = 'items/item_category_definitions.yml'
DROP_DOCUMENT = 'item_drop_presentations.yml'
ITEM_CATEGORIES = {
    'items/battery.yml': ['battery'],
    'items/drone.yml': ['drone'],
    'items/kit.yml': ['kit'],
    'items/engine.yml': ['engine'],
    'items/heavy_weapon.yml': ['heavy_weapon'],
    'items/hull.yml': ['light_hull', 'medium_hull', 'heavy_hull'],
    'items/light_weapon.yml': ['light_weapon'],
    'items/materials.yml': ['material'],
    'items/medium_weapon.yml': ['medium_weapon'],
    'items/mining_laser.yml': ['mining_lasers'],
    'items/products.yml': ['product'],
    'items/radar_scanner.yml': ['radar_scanner'],
    'items/reactor.yml': ['reactor'],
    'items/repairing_laser.yml': ['repairing_lasers'],
    'items/resources.yml': ['resource'],
    'items/shield_generator.yml': ['shield_generator'],
    'items/tool_fixture.yml': ['tool_fixture'],
    'items/hightech_slot.yml': ['hightech_slot'],
    'items/psionic_runtime.yml': ['psionic_runtime'],
    'items/turrets.yml': ['turret'],
    'items/shard_definitions.yml': ['shard'],
    'items/stardust_definition.yml': ['stardust'],
}
ITEM_ROOTS = {
    'items/shard_definitions.yml': 'ShardDefinitions',
    'items/stardust_definition.yml': 'StardustDefinitions',
}

_ROOT_CATALOGUES = (
    ('modifier_definitions', 'modifier_definitions.schema', 'ModifierDefinitions', 'modifiers', 'Id'),
    ('equipment_tier_definitions', 'equipment_tier_definitions.schema', 'EquipmentTierDefinitions', 'equipment_tiers', 'Tier'),
    ('shard_quality_definitions', 'shard_quality_definitions.schema', 'ShardQualityDefinitions', 'shard_qualities', 'Id'),
    ('stardust_quality_definitions', 'stardust_quality_definitions.schema', 'StardustQualityDefinitions', 'stardust_qualities', 'Id'),
    ('ability_definitions', 'ability_schema', 'AbilityDefinitions', 'abilities', 'Id'),
    ('stat_definitions', 'stat_definition_schema', 'StatDefinitions', 'stats', 'Id'),
    ('behaviour_classification_definitions', 'behaviour_classification_schema', 'BehaviourClassifications', 'classifications', 'Id'),
    ('behaviour_definitions', 'behaviour_schema', 'BehaviourDefinitions', 'behaviours', 'Id'),
    ('conditions', 'condition_schema', 'Conditions', 'conditions', 'Id'),
    ('damage_sources', 'damage_source_schema', 'DamageSources', 'damage', 'Id'),
    ('effect_definitions', 'effect_definition_schema', 'EffectDefinitions', 'effects', 'Id'),
    ('projectile_definitions', 'projectile_schema', 'ProjectileDefinitions', 'projectiles', 'Id'),
    ('weapon_archetypes', 'weapon_archetypes.schema', 'WeaponArchetypes', 'weapon_archetypes', 'Id'),
    ('sound_effects', 'sound_effects.schema', 'SoundEffects', 'sound_effects', 'Id'),
    ('explosion_definitions', 'explosion_definitions.schema', 'ExplosionDefinitions', 'explosions', 'Id'),
    ('item_drop_presentations', 'item_drop_presentations.schema', 'ItemDropPresentations', 'item_drop_presentations', 'Id'),
    ('ship_presentations', 'ship_presentations.schema', 'ShipPresentations', 'ship_presentations', 'Id'),
    ('ship_definitions', 'ship_schema', 'Ships', 'ships', 'Name'),
    ('enemies', 'enemies.schema', 'Enemies', 'enemies', 'Name'),
    ('spawning_definition', 'spawning_definition.schema', 'SpawningDefinitions', 'spawning_definitions', 'Id'),
    ('turret_presentations', 'turret_presentations.schema', 'TurretPresentations', 'turret_presentations', 'Id'),
    ('space_station_presentations', 'space_station_presentations.schema', 'SpaceStationPresentations', 'space_station_presentations', 'Id'),
    ('space_station_definitions', 'space_station_schema', 'SpaceStations', 'stations', 'Id'),
    ('targeting_definitions', 'targeting_schema', 'TargetingDefinitions', 'targeting', 'Id'),
)

_COLLECTIONS = tuple(
    Collection(name + '.yml', (field,), kind, key)
    for name, _, field, kind, key in _ROOT_CATALOGUES
) + tuple(
    Collection(path, (ITEM_ROOTS.get(path, 'Items'),), 'items', 'Id')
    for path in ITEM_CATEGORIES
) + (
    Collection('weapon_presentations.yml', ('WeaponPresentations',), 'weapon_presentations', 'Id'),
    Collection('weapon_presentations.yml', ('ToolPresentations',), 'tool_presentations', 'Id'),
    Collection('items/equipment_category_definitions.yml', ('EquipmentCategoryDefinitions',), 'equipment_categories', 'Id'),
    Collection(CATEGORY_DOCUMENT, ('Categories',), 'categories', 'Id'),
    Collection('items/tab_category_definition.yml', ('Tabs',), 'tabs', 'Id'),
    Collection('crafting/crafting_recipe_definitions.yml', ('CraftingRecipeDefinitions',), 'recipes', 'Id'),
    Collection('loadouts/loadouts.yml', ('Loadouts',), 'loadouts', 'Id'),
    Collection('loadouts/starting_inventories.yml', ('StartingInventories',), 'inventories', 'Id'),
    Collection('loadouts/station_loadout.yml', ('StationLoadouts',), 'station_loadouts', 'Id'),
    Collection('worlds/celestial_definitions.yml', ('Celestials',), 'celestials', 'Id'),
    Collection('worlds/celestial_resources.yml', ('Celestials',), 'celestial_resources', 'GameType'),
    Collection('worlds/asteroids/asteroid_types.yml', ('Types',), 'asteroid_types', 'Id'),
    Collection('worlds/asteroids/asteroid_fields.yml', ('Fields',), 'asteroid_fields', 'Id'),
    Collection('worlds/asteroids/asteroid_families.yml', ('Images',), 'asteroid_images', 'Id'),
    Collection('worlds/asteroids/asteroid_families.yml', ('Archetypes',), 'asteroid_archetypes', 'ArchetypeId'),
)

_SCHEMAS = {name + '.yml': schema + '.yml' for name, schema, _, _, _ in _ROOT_CATALOGUES}
_SCHEMAS.update({
    CATEGORY_DOCUMENT: 'items/item_category_schema.yml',
    'items/tab_category_definition.yml': 'items/tab_category.schema.yml',
    'worlds/celestial_definitions.yml': 'worlds/celestial_definitions.schema.yml',
    'worlds/universe.yml': 'worlds/universe.schema.yml',
})

# These names are format-defined references, not guesses based on an Id suffix.
_GAMEPLAY_SCALARS = {
    'EquipmentCategoryId': 'equipment_categories',
    'CategoryId': 'categories', 'TabCategoryId': 'tabs', 'ItemId': 'items',
    'AbilityId': 'abilities', 'BehaviourId': 'behaviours', 'EffectId': 'effects',
    'OnApplyEffectId': 'effects', 'OnExpireEffectId': 'effects',
    'TargetingId': 'targeting', 'ProjectileId': 'projectiles', 'StatId': 'stats',
    'DamageSourceId': 'damage', 'DamageSource': 'damage',
    'StartingInventoryId': 'inventories',
}
_GAMEPLAY_ARRAYS = {
    'AdditionalModifierIds': 'modifiers', 'OfferedModifierIds': 'modifiers',
    'RuntimeIds': 'items', 'EffectIds': 'effects', 'ClassificationIds': 'classifications',
    'ModifiedStatIds': 'stats', 'BlockedByConditions': 'conditions',
    'GrantedConditions': 'conditions', 'GrantedConditionsAfterFirstTick': 'conditions',
    'CraftingRecipeIds': 'recipes', 'UpgradeEquipmentCategoryIds': 'equipment_categories',
}
_WEAPON_SCALARS = {**_GAMEPLAY_SCALARS, 'PresentationId': 'weapon_presentations'}
_TOOL_SCALARS = {**_GAMEPLAY_SCALARS, 'PresentationId': 'tool_presentations'}

# The same field name can refer to different catalogues within a single row.
ROW_REFERENCES = {
    'items/light_weapon.yml': {('Items', 'Archetype'): 'weapon_archetypes'},
    'items/medium_weapon.yml': {('Items', 'Archetype'): 'weapon_archetypes'},
    'items/turrets.yml': {('Items', 'TurretPresentationId'): 'turret_presentations'},
    'explosion_definitions.yml': {('ExplosionDefinitions', 'SoundId'): 'sound_effects'},
    'weapon_presentations.yml': {
        ('WeaponPresentations', 'ImpactExplosionId'): 'explosions',
        ('WeaponPresentations', 'FireSoundId'): 'sound_effects',
        ('WeaponPresentations', 'MetalImpactSoundId'): 'sound_effects',
        ('WeaponPresentations', 'ShieldImpactSoundId'): 'sound_effects',
        ('ToolPresentations', 'PulseSoundId'): 'sound_effects',
        ('ToolPresentations', 'MiningLoopSoundId'): 'sound_effects',
    },
    'ship_presentations.yml': {
        ('ShipPresentations', 'ExplosionId'): 'explosions',
        ('ShipPresentations', 'EngineIdleId'): 'sound_effects',
        ('ShipPresentations', 'EngineAcceleratingId'): 'sound_effects',
        ('ShipPresentations', 'EngineCruisingId'): 'sound_effects',
        ('ShipPresentations', 'EngineAfterburnerId'): 'sound_effects',
    },
    'space_station_presentations.yml': {('SpaceStationPresentations', 'ExplosionId'): 'explosions'},
    'ship_definitions.yml': {('Ships', 'PresentationId'): 'ship_presentations'},
    'space_station_definitions.yml': {
        ('SpaceStations', 'PresentationId'): 'space_station_presentations',
        ('SpaceStations', 'SpawningDefinitionId'): 'spawning_definitions',
    },
    'enemies.yml': {
        ('Enemies', 'PresentationId'): 'ship_presentations',
        ('Enemies', 'Weapon', 'PresentationId'): 'weapon_presentations',
        ('Enemies', 'Turrets', '*', 'PresentationId'): 'weapon_presentations',
        ('Enemies', 'Turrets', '*', 'TurretPresentationId'): 'turret_presentations',
    },
}


def gameplay_references(document):
    if document == CATEGORY_DOCUMENT:
        return {**_GAMEPLAY_SCALARS, 'DropPresentationId': 'item_drop_presentations'}, _GAMEPLAY_ARRAYS
    if document in ('ship_definitions.yml', 'space_station_definitions.yml'):
        return _GAMEPLAY_SCALARS, {**_GAMEPLAY_ARRAYS, 'TurretIds': 'items'}
    if document == 'spawning_definition.yml':
        return {'ShipId': 'enemies'}, {}
    if document == 'sound_effects.yml':
        return {'ShieldDownId': 'sound_effects', 'ShieldRechargeId': 'sound_effects',
                'ShieldUpId': 'sound_effects', 'WeaponSystemToggleId': 'sound_effects',
                'LandingId': 'sound_effects', 'TakeOffId': 'sound_effects',
                'DronesId': 'sound_effects', 'KitsId': 'sound_effects',
                'ItemPickupId': 'sound_effects', 'MiningBreakLooseId': 'sound_effects',
                'DisruptiveExplosionCastId': 'sound_effects', 'DisruptiveExplosionBlastId': 'sound_effects',
                'PurgeCastId': 'sound_effects'}, {}
    if document in ('items/light_weapon.yml', 'items/medium_weapon.yml', 'items/heavy_weapon.yml',
                    'items/turrets.yml', 'effect_definitions.yml'):
        return _WEAPON_SCALARS, _GAMEPLAY_ARRAYS
    if document in ('items/mining_laser.yml', 'items/repairing_laser.yml'):
        return _TOOL_SCALARS, _GAMEPLAY_ARRAYS
    return _GAMEPLAY_SCALARS, _GAMEPLAY_ARRAYS


def describe_collections(documents=None) -> tuple[Collection, ...]:
    if documents is None:
        return _COLLECTIONS
    return tuple(collection for collection in _COLLECTIONS if collection.document in documents)


def schema_for_path(path: str) -> str | None:
    if path in _SCHEMAS:
        return _SCHEMAS[path]
    return path.removesuffix('.yml') + '.schema.yml'


def bundle_path(document):
    """Map entity paths to the game's CatalogueSource.UserPath directories."""
    if document in ('ship_definitions.yml', 'ship_presentations.yml', 'enemies.yml'):
        return 'config/ships/' + document
    if '/' not in document and document != 'music.yml':
        return 'config/gameplay/' + document
    if document.startswith('worlds/asteroids/'):
        document = document.removeprefix('worlds/')
    return 'config/' + document


def value_at(document, pointer):
    value = document
    for part in pointer:
        value = value[part]
    return value


def describe_entities(documents: dict) -> list[Entity]:
    entities = []
    for collection in _COLLECTIONS:
        if collection.document not in documents:
            continue
        rows = value_at(documents[collection.document], collection.pointer)
        for index, row in enumerate(rows):
            entities.append(Entity(collection.kind, row[collection.key_field],
                                   collection.document, collection.pointer + (index,), collection.key_field))
    atlas_path = 'worlds/asteroids/asteroid_families.yml'
    if atlas_path in documents:
        entities.append(Entity('asteroid_atlases', documents[atlas_path]['AtlasId'], atlas_path, (), 'AtlasId'))
    return entities


def ingredient_quality_kinds(documents: dict) -> dict[str, str]:
    kinds = {}
    for path, root, kind in (
            ('items/shard_definitions.yml', 'ShardDefinitions', 'shard_qualities'),
            ('items/stardust_definition.yml', 'StardustDefinitions', 'stardust_qualities')):
        for item in documents.get(path, {}).get(root, []):
            kinds[item['Id']] = kind
    return kinds


def celestial_types(documents: dict) -> dict[str, list[str]]:
    types = {}
    for row in documents.get('worlds/celestial_definitions.yml', {}).get('Celestials', []):
        types.setdefault(row['GameType'], []).append(row['Id'])
    return types


def eligible_planet_types(documents: dict, system_size: str) -> set[str]:
    sizes = ('small', 'medium', 'large')
    candidates = set(sizes[:sizes.index(system_size) + 1])
    definitions = documents.get('worlds/celestial_definitions.yml', {}).get('Celestials', [])
    eligible = {row['GameType'] for row in definitions if 'planets' in row['Roles']}
    for profile in documents['worlds/universe.yml']['Sizes'].values():
        if not profile['Systems'][system_size][0]:
            return set()
        allowed = candidates.intersection(profile['AllowedPlanetSizes'])
        eligible.intersection_update(row['GameType'] for row in definitions
                                     if 'planets' in row['Roles'] and not allowed.isdisjoint(row['Sizes']))
    return eligible


def describe_references(documents: dict) -> list[Reference]:
    references = []

    def add(document, pointer, kind, value):
        if value is not None:
            references.append(Reference(document, pointer, kind, value))

    def walk(document, node, pointer, scalars, arrays):
        if isinstance(node, dict):
            for key, value in node.items():
                location = pointer + (key,)
                if key in scalars:
                    add(document, location, scalars[key], value)
                elif key in arrays:
                    for index, entry in enumerate(value):
                        add(document, location + (index,), arrays[key], entry)
                else:
                    walk(document, value, location, scalars, arrays)
        elif isinstance(node, list):
            for index, value in enumerate(node):
                walk(document, value, pointer + (index,), scalars, arrays)

    for document, contents in documents.items():
        if not document.startswith('worlds/'):
            walk(document, contents, (), *gameplay_references(document))
            for (root, *path), kind in ROW_REFERENCES.get(document, {}).items():
                for index, row in enumerate(contents[root]):
                    if '*' in path:
                        collection, _, field = path
                        for slot, entry in enumerate(row.get(collection, [])):
                            add(document, (root, index, collection, slot, field), kind, entry.get(field))
                    else:
                        add(document, (root, index, *path), kind, value_at(row, path[:-1]).get(path[-1]))
            for index, item in enumerate(contents.get('Items', [])):
                if 'Tier' in item:
                    add(document, ('Items', index, 'Tier'), 'equipment_tiers', item['Tier'])
        elif document == 'worlds/asteroids/asteroid_types.yml':
            walk(document, contents, (), {'ResourceItemId': 'items'}, {})
        elif document == 'worlds/asteroids/asteroid_fields.yml':
            walk(document, contents, (), {
                'TypeId': 'asteroid_types', 'AtlasId': 'asteroid_atlases',
                'ArchetypeId': 'asteroid_archetypes',
            }, {})
        elif document == 'worlds/asteroids/asteroid_families.yml':
            walk(document, contents, (), {'TypeId': 'asteroid_types', 'Image': 'asteroid_images'}, {})
        elif document == 'worlds/celestial_resources.yml':
            walk(document, contents, (), {'GameType': 'celestial_types'}, {'Resources': 'items'})
        elif document == 'worlds/universe.yml':
            for size, game_type in contents['RequiredPlanets'].items():
                add(document, ('RequiredPlanets', size), 'celestial_types', game_type)

    inventory_path = 'loadouts/starting_inventories.yml'
    quality_kinds = ingredient_quality_kinds(documents)
    for index, inventory in enumerate(documents.get(inventory_path, {}).get('StartingInventories', [])):
        for slot, item in enumerate(inventory['Items']):
            if 'QualityId' in item and item['ItemId'] in quality_kinds:
                add(inventory_path, ('StartingInventories', index, 'Items', slot, 'QualityId'),
                    quality_kinds[item['ItemId']], item['QualityId'])

    loadout_path = 'loadouts/loadouts.yml'
    for index, loadout in enumerate(documents.get(loadout_path, {}).get('Loadouts', [])):
        for selected_index, selected in enumerate(loadout['SelectedAbilities']):
            if selected['Kind'] == 'Consumable':
                add(loadout_path, ('Loadouts', index, 'SelectedAbilities', selected_index, 'Key'),
                    'items', selected['Key'])
    return references
