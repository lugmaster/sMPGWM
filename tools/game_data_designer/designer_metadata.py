"""Form relation hints derived from the same explicit catalogue references."""

from .catalog import ITEM_FILES, _ENEMY_SCALARS, _GAMEPLAY_ARRAYS, _GAMEPLAY_SCALARS, ingredient_quality_kinds


def reference_rules(documents):
    rules = []
    for document in documents:
        scalars = {}
        arrays = {}
        if document == 'enemies.yml':
            scalars = _ENEMY_SCALARS
        elif not document.startswith('worlds/'):
            scalars = _GAMEPLAY_SCALARS
            arrays = _GAMEPLAY_ARRAYS
        elif document == 'worlds/asteroids/asteroid_types.yml':
            scalars = {'ResourceItemId': 'items'}
        elif document == 'worlds/asteroids/asteroid_fields.yml':
            scalars = {'TypeId': 'asteroid_types', 'AtlasId': 'asteroid_atlases', 'ArchetypeId': 'asteroid_archetypes'}
        elif document == 'worlds/asteroids/asteroid_families.yml':
            scalars = {'TypeId': 'asteroid_types', 'Image': 'asteroid_images'}
        elif document == 'worlds/celestial_definitions.yml':
            scalars = {'GameType': 'celestial_types'}
        elif document == 'worlds/celestial_resources.yml':
            arrays = {'Resources': 'items'}
        elif document == 'worlds/universe.yml':
            rules.append({'document': document, 'path': ['RequiredPlanets', '*'], 'target_kind': 'celestial_types'})
        for field, kind in scalars.items():
            rule = {'document': document, 'path': ['**', field], 'target_kind': kind}
            if document == 'enemies.yml' and field == 'ItemId':
                rule['target_where'] = {'field': 'CategoryId', 'equals': 'resource'}
            rules.append(rule)
        for field, kind in arrays.items():
            rule = {'document': document, 'path': ['**', field, '*'], 'target_kind': kind}
            if field == 'OfferedModifierIds':
                if document == 'items/shard_definitions.yml':
                    rule['target_where'] = {'field': 'Operation', 'equals': 'Flat'}
                elif document == 'items/stardust_definition.yml':
                    rule['target_where'] = {'field': 'Operation', 'equals': 'Increased'}
            rules.append(rule)
        if document in {'items/' + name + '.yml' for name in ITEM_FILES}:
            rules.append({'document': document, 'path': ['Items', '*', 'Tier'], 'target_kind': 'equipment_tiers'})
        if document == 'loadouts/starting_inventories.yml':
            for item_id, kind in ingredient_quality_kinds(documents).items():
                rules.append({'document': document, 'path': ['StartingInventories', '*', 'Items', '*', 'QualityId'],
                              'target_kind': kind, 'when': {'sibling': 'ItemId', 'equals': item_id}, 'only_when': True})
        if document == 'loadouts/loadouts.yml':
            rules.append({'document': document, 'path': ['Loadouts', '*', 'SelectedAbilities', '*', 'Key'],
                          'target_kind': 'items', 'when': {'sibling': 'Kind', 'equals': 'Consumable'}})
    return rules
