"""Form relation hints derived from the same explicit catalogue references."""

from .catalog import ITEM_FILES, ROW_REFERENCES, eligible_planet_types, gameplay_references, ingredient_quality_kinds


def reference_rules(documents):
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
            if field == 'ResourceItemId' or (document == 'enemies.yml' and field == 'ItemId'):
                rule['target_where'] = {'field': 'CategoryId', 'equals': 'resource'}
            rules.append(rule)
        for field, kind in arrays.items():
            rule = {'document': document, 'path': ['**', field, '*'], 'target_kind': kind}
            if field == 'Resources':
                rule['target_where'] = {'field': 'CategoryId', 'equals': 'resource'}
            if field == 'RuntimeIds':
                rule['target_where'] = {'field': 'CategoryId', 'equals': 'psionic_runtime'}
            if field == 'TurretIds':
                rule['target_where'] = {'field': 'CategoryId', 'equals': 'turret'}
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
                          'target_kind': 'items', 'when': {'sibling': 'Kind', 'equals': 'Consumable'},
                          'target_where': {'field': 'CategoryId', 'in': ['drone', 'kit']}})
    return rules
