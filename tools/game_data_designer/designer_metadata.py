"""Form relation hints derived from the same explicit catalogue references."""

from .catalog import (
    CATEGORY_DOCUMENT, ITEM_KINDS, ITEM_ROOTS, ROW_REFERENCES,
    eligible_planet_types, gameplay_references, ingredient_quality_kinds,
)


def reference_rules(documents):
    def item_filter(*kinds):
        categories = documents.get(CATEGORY_DOCUMENT, {}).get('Categories', [])
        return {'field': 'CategoryId', 'in': [row['Id'] for row in categories if row['ItemKind'] in kinds]}

    rules = []
    for document in documents:
        scalars = {}
        arrays = {}
        if not document.startswith('worlds/'):
            scalars, arrays = gameplay_references(document)
            for (root, *path), kind in ROW_REFERENCES.get(document, {}).items():
                rules.append({'document': document, 'path': [root, '*', *path], 'target_kind': kind})
        elif document == 'worlds/asteroids/asteroid_types.yml':
            scalars = {'ResourceItemId': 'items'}
        elif document == 'worlds/asteroids/asteroid_fields.yml':
            scalars = {'TypeId': 'asteroid_types', 'AtlasId': 'asteroid_atlases', 'ArchetypeId': 'asteroid_archetypes'}
        elif document == 'worlds/asteroids/asteroid_families.yml':
            scalars = {'TypeId': 'asteroid_types', 'Image': 'asteroid_images'}
        elif document == 'worlds/celestial_resources.yml':
            rules.append({'document': document, 'path': ['Celestials', '*', 'GameType'],
                          'target_kind': 'celestials', 'target_field': 'GameType'})
            arrays = {'Resources': 'items'}
        elif document == 'worlds/universe.yml':
            for size in ('small', 'medium', 'large'):
                rules.append({'document': document, 'path': ['RequiredPlanets', size],
                              'target_kind': 'celestials', 'target_field': 'GameType',
                              'target_where': {'field': 'GameType', 'in': sorted(eligible_planet_types(documents, size))}})
        for field, kind in scalars.items():
            rule = {'document': document, 'path': ['**', field], 'target_kind': kind}
            if field == 'CategoryId' and document in ITEM_KINDS:
                root = ITEM_ROOTS.get(document, 'Items')
                rule['path'] = [root, '*', field]
                rule['target_where'] = {'field': 'ItemKind', 'in': ITEM_KINDS[document]}
            if field == 'ResourceItemId' or (document == 'enemies.yml' and field == 'ItemId'):
                rule['target_where'] = item_filter('resource')
            rules.append(rule)
        for field, kind in arrays.items():
            rule = {'document': document, 'path': ['**', field, '*'], 'target_kind': kind}
            if field == 'Resources':
                rule['target_where'] = item_filter('resource')
            if field == 'RuntimeIds':
                rule['target_where'] = item_filter('psionic_runtime')
            if field == 'TurretIds':
                rule['target_where'] = item_filter('turret')
            if field == 'OfferedModifierIds':
                if document == 'items/shard_definitions.yml':
                    rule['target_where'] = {'field': 'Operation', 'equals': 'Flat'}
                elif document == 'items/stardust_definition.yml':
                    rule['target_where'] = {'field': 'Operation', 'equals': 'Increased'}
            rules.append(rule)
        if document in ITEM_KINDS and document not in ITEM_ROOTS:
            rules.append({'document': document, 'path': ['Items', '*', 'Tier'], 'target_kind': 'equipment_tiers'})
            rules.append({'document': document, 'path': ['Items', '*', 'RuntimeSlots', 'CategoryId'],
                          'target_kind': 'categories', 'target_where': {'field': 'ItemKind', 'in': ['psionic_runtime']}})
        if document == 'loadouts/starting_inventories.yml':
            for item_id, kind in ingredient_quality_kinds(documents).items():
                rules.append({'document': document, 'path': ['StartingInventories', '*', 'Items', '*', 'QualityId'],
                              'target_kind': kind, 'when': {'sibling': 'ItemId', 'equals': item_id}, 'only_when': True})
        if document == 'loadouts/loadouts.yml':
            rules.append({'document': document, 'path': ['Loadouts', '*', 'SelectedAbilities', '*', 'Key'],
                          'target_kind': 'items', 'when': {'sibling': 'Kind', 'equals': 'Consumable'},
                          'target_where': item_filter('drone', 'kit')})
    return rules
