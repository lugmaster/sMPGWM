import copy
import unittest

from tools.game_data_designer.catalog import (
    CATEGORY_DOCUMENT, ITEM_CATEGORIES, ITEM_ROOTS, describe_collections, describe_entities, describe_references,
    schema_for_path, value_at,
)
from tools.game_data_designer.validation import schema_errors, validate_documents
from tools.game_data_designer.designer_metadata import reference_rules
from tools.game_data_designer.tests.database import SEED
from tools.game_data_designer.yaml_io import encode, parse_yaml, schema_valid


class CatalogTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.documents = {}
        cls.schemas = {}
        for directory, target in ((SEED / 'entities', cls.documents), (SEED / 'schemas', cls.schemas)):
            for path in directory.rglob('*.yml'):
                target[path.relative_to(directory).as_posix()] = parse_yaml(path.read_bytes())

    def test_bundled_documents_and_all_reference_pointers_are_valid(self):
        self.assertEqual([], validate_documents(self.documents, self.schemas))
        self.assertTrue(self.documents)
        for collection in describe_collections(self.documents):
            self.assertIsInstance(value_at(self.documents[collection.document], collection.pointer), list)
        for entity in describe_entities(self.documents):
            self.assertEqual(entity.key, value_at(self.documents[entity.document], entity.pointer)[entity.key_field])
        for reference in describe_references(self.documents):
            self.assertEqual(reference.target_key, value_at(self.documents[reference.document], reference.pointer))

    def test_fixed_category_ids_match_schemas_and_reference_filters(self):
        categories = self.documents[CATEGORY_DOCUMENT]['Categories']
        expected = [key for ids in ITEM_CATEGORIES.values() for key in ids]
        self.assertCountEqual(expected, [row['Id'] for row in categories])
        category_schema = self.schemas[schema_for_path(CATEGORY_DOCUMENT)]
        self.assertCountEqual(expected, category_schema['properties']['Categories']['items']['properties']['Id']['enum'])
        rules = reference_rules(self.documents)
        for path, target in ITEM_CATEGORIES.items():
            with self.subTest(path=path):
                root = ITEM_ROOTS.get(path, 'Items')
                rule = next(row for row in rules if row['document'] == path and row['path'] == [root, '*', 'CategoryId'])
                self.assertEqual({'field': 'Id', 'in': target}, rule['target_where'])
                category = self.schemas[schema_for_path(path)]['properties'][root]['items']['properties']['CategoryId']
                self.assertCountEqual(target, category.get('enum', [category.get('const')]))

    def test_hulls_and_shields_are_modules_and_consumables_keep_their_shared_tab(self):
        tabs = {row['Id'] for row in self.documents['items/tab_category_definition.yml']['Tabs']}
        self.assertNotIn('defense', tabs)
        categories = {row['Id']: row.get('TabCategoryId') for row in self.documents[CATEGORY_DOCUMENT]['Categories']}
        for key in ('light_hull', 'medium_hull', 'heavy_hull', 'shield_generator'):
            self.assertEqual('modules', categories[key])
        self.assertEqual({'drone', 'kit'}, {key for key, tab in categories.items() if tab == 'consumable'})

    def test_recipes_require_exact_category_identity(self):
        documents = copy.deepcopy(self.documents)
        recipes = documents['crafting/crafting_recipe_definitions.yml']['CraftingRecipeDefinitions']
        next(row for row in recipes if row['Id'] == 'hydrogen_recipe')['CategoryId'] = 'product'
        errors = validate_documents(documents, self.schemas)
        self.assertTrue(any('hydrogen_recipe: CategoryId' in error for error in errors), errors)

    def test_drone_and_kit_sources_enforce_category_and_target_fields(self):
        documents = copy.deepcopy(self.documents)
        drones = documents['items/drone.yml']['Items']
        kits = documents['items/kit.yml']['Items']
        self.assertTrue(any(row['Id'] == 'salvage_drones' for row in drones))
        del drones[0]['Targets']
        drones[1]['CategoryId'] = 'kit'
        kits[0]['AffectedTargets'] = ['Self']
        kits[1]['CategoryId'] = 'drone'
        errors = validate_documents(documents, self.schemas)
        for row, field in ((drones[0], 'Targets'), (kits[0], 'AffectedTargets'),
                           (drones[1], 'CategoryId'), (kits[1], 'CategoryId')):
            self.assertTrue(any(row['Id'] in error and field in error for error in errors), errors)

    def test_runtime_slot_requires_psionic_runtime_category(self):
        documents = copy.deepcopy(self.documents)
        equipment = documents['items/hightech_slot.yml']['Items']
        next(row for row in equipment if row['Id'] == 'psionic_amplifier')['RuntimeSlots']['CategoryId'] = 'material'
        errors = validate_documents(documents, self.schemas)
        self.assertTrue(any('RuntimeSlots' in error and 'psionic_runtime' in error for error in errors), errors)

    def test_mass_classes_require_unique_ids_and_increasing_thresholds_from_zero(self):
        for index, field, value in ((0, 'MinMass', 1), (2, 'MinMass', 450), (2, 'MinMass', 460.000001),
                                    (2, 'Id', 'light'), (0, 'AccelerationFactor', 0), (0, 'RotationFactor', 1.01),
                                    (0, 'BrakingFactor', 1e-50)):
            with self.subTest(index=index, field=field, value=value):
                document = copy.deepcopy(self.documents['mass_classes.yml'])
                document['MassClasses'][index][field] = value
                errors = validate_documents({'mass_classes.yml': document}, self.schemas)
                self.assertTrue(any('mass_classes.yml' in error and field in error for error in errors), errors)

    def test_hightech_mount_and_tool_constraints_match_the_runtime(self):
        documents = copy.deepcopy(self.documents)
        starter, dev = documents['loadouts/loadouts.yml']['Loadouts']
        dev['Equipment'].extend([{'Slot': 'hightech_slot_1', 'ItemId': 'heavy_weapon_upgrade'},
                                 {'Slot': 'hightech_slot_2', 'ItemId': 'heavy_weapon_upgrade'}])
        starter['Equipment'].append({'Slot': 'hightech_slot_1', 'ItemId': 'pale_cyan_shard'})
        starter['Equipment'].append({'Slot': 'weapon_2', 'ItemId': 'hercules_mk1'})
        starter['Equipment'].append({'Slot': 'tool_1', 'ItemId': 'mining_laser_mk1'})
        starter['SelectedAbilities'] = [{'Kind': 'Consumable', 'Key': 'repair_drone', 'AbilityId': 'raiseHealth'}]
        documents['items/tool_fixture.yml']['Items'][0]['ToolSlots'] = 1
        errors = validate_documents(documents, self.schemas)
        for expected in ('duplicate high-tech module', 'does not fit weapon_2', 'insufficient tool slots',
                         'pale_cyan_shard does not fit hightech_slot_1'):
            self.assertTrue(any(expected in error for error in errors), errors)

    def test_hightech_modules_cannot_repeat_an_archetype_across_tiers(self):
        documents = copy.deepcopy(self.documents)
        starter = documents['loadouts/loadouts.yml']['Loadouts'][0]
        starter['Equipment'].extend([{'Slot': 'hightech_slot_1', 'ItemId': 'armor_reinforcement'},
                                     {'Slot': 'hightech_slot_2', 'ItemId': 'armor_reinforcement_mk2'}])
        errors = validate_documents(documents, self.schemas)
        self.assertTrue(any('duplicate high-tech module' in error for error in errors), errors)

    def test_only_light_and_medium_weapons_reference_set_bonuses(self):
        documents = copy.deepcopy(self.documents)
        expected = {'items/light_weapon.yml', 'items/medium_weapon.yml'}
        refs = [ref for ref in describe_references(documents) if ref.target_kind == 'weapon_archetypes']
        self.assertEqual(expected, {ref.document for ref in refs})
        self.assertEqual(sum(len(documents[path]['Items']) for path in expected), len(refs))
        laser = next(item for item in documents['items/light_weapon.yml']['Items'] if item['Id'] == 'laser_mk1')
        laser['Damage'] = 1.7e308
        errors = validate_documents(documents, self.schemas)
        self.assertTrue(any('SetBonusPercent' in error for error in errors), errors)
        documents['items/light_weapon.yml']['Items'][0]['Archetype'] = 'Unknown'
        errors = validate_documents(documents, self.schemas)
        self.assertTrue(any('unknown weapon_archetypes reference' in error for error in errors), errors)

    def test_firing_groups_allow_matching_archetypes_and_reject_mixed_or_heavy_pairs(self):
        documents = copy.deepcopy(self.documents)
        starter = documents['loadouts/loadouts.yml']['Loadouts'][0]
        second = {'Slot': 'weapon_2', 'ItemId': 'vulcan_mk2'}
        starter['Equipment'].extend([{'Slot': 'hightech_slot_1', 'ItemId': 'heavy_weapon_upgrade'}, second])
        starter['PrimaryWeapons'] = ['weapon_1', 'weapon_2']
        starter['SecondaryWeapons'] = ['weapon_2', 'weapon_1']
        self.assertEqual([], validate_documents(documents, self.schemas))
        for item in ('laser_mk1', 'hercules_mk1'):
            second['ItemId'] = item
            errors = validate_documents(documents, self.schemas)
            for group in ('PrimaryWeapons', 'SecondaryWeapons'):
                self.assertTrue(any(group in error and 'same archetype' in error for error in errors), errors)
        starter['PrimaryWeapons'] = ['weapon_1']
        starter['SecondaryWeapons'] = ['weapon_2']
        self.assertEqual([], validate_documents(documents, self.schemas))

    def test_hull_sizes_share_the_hull_slot(self):
        documents = copy.deepcopy(self.documents)
        starter = documents['loadouts/loadouts.yml']['Loadouts'][0]
        slot = next(entry for entry in starter['Equipment'] if entry['Slot'] == 'hull')
        hulls = documents['items/hull.yml']['Items']
        for category in ('light_hull', 'medium_hull', 'heavy_hull'):
            with self.subTest(category=category):
                slot['ItemId'] = next(item['Id'] for item in hulls if item['CategoryId'] == category)
                self.assertEqual([], validate_documents(documents, self.schemas))
        slot['ItemId'] = 'ion_thruster'
        self.assertTrue(any('does not fit hull' in error for error in validate_documents(documents, self.schemas)))

    def test_runtimes_have_a_dedicated_inventory_tab(self):
        documents = copy.deepcopy(self.documents)
        categories = documents['items/item_category_definitions.yml']['Categories']
        next(c for c in categories if c['Id'] == 'psionic_runtime')['TabCategoryId'] = 'modules'
        errors = validate_documents(documents, self.schemas)
        self.assertTrue(any('psionic_runtime' in error and 'runtimes' in error for error in errors), errors)

    def test_runtime_slots_reject_invalid_loadouts_and_duplicate_skills(self):
        documents = copy.deepcopy(self.documents)
        starter = documents['loadouts/loadouts.yml']['Loadouts'][0]
        amplifier = dict(Slot='hightech_slot_1', ItemId='psionic_amplifier')
        starter['Equipment'].append(amplifier)
        runtimes = documents['items/psionic_runtime.yml']['Items']
        runtime = runtimes[0]['Id']
        runtimes.append(dict(runtimes[0], Id='custom_runtime'))
        for slots in ([runtime, None, runtime], [runtime, 'custom_runtime'], [None, 'repair_drone'],
                      [None, None, None, None], ['unknown_runtime']):
            with self.subTest(slots=slots):
                amplifier['RuntimeIds'] = slots
                errors = validate_documents(documents, self.schemas)
                self.assertTrue(any('loadouts/loadouts.yml' in error and 'starter' in error for error in errors), errors)
        amplifier['RuntimeIds'] = [None, runtime, None]
        self.assertEqual([], validate_documents(documents, self.schemas))

    def with_projectile_ability(self):
        documents = copy.deepcopy(self.documents)
        abilities = documents['ability_definitions.yml']['AbilityDefinitions']
        original = next(row for row in abilities if row['Id'] == 'disrupted')
        abilities.append(dict(original, Id='launchRocket', EffectId='launchRocket', AffectedTargets=['Enemy']))
        documents['effect_definitions.yml']['EffectDefinitions'].append(dict(
            Id='launchRocket', DisplayName='Launch Rocket', Description='Launch a rocket.',
            Kind='LaunchProjectile', ProjectileId='hazardous_rocket', PresentationId='rocket_standard'))
        return documents

    def test_damage_sources_require_defense_values_independent_of_delivery(self):
        path = 'damage_sources.yml'
        schema = self.schemas[schema_for_path(path)]
        for field, value in (('ShieldDamageMultiplier', 0), ('HullDamageMultiplier', -1),
                             ('ArmorPenetrationPercent', -1), ('ArmorPenetrationPercent', 101),
                             ('AllowArmorPenetrationModifiers', 'false'), ('DeliveryType', 'Projectile')):
            with self.subTest(field=field, value=value):
                document = copy.deepcopy(self.documents[path])
                document['DamageSources'][0][field] = value
                errors = schema_errors(document, schema, path)
                self.assertTrue(any(field in error for error in errors), errors)

    def test_unsupported_projectile_modes_identify_the_projectile_and_field(self):
        documents = copy.deepcopy(self.documents)
        projectiles = documents['projectile_definitions.yml']['ProjectileDefinitions']
        rocket = next(row for row in projectiles if row['Id'] == 'standard_rocket')
        rocket.update(Collision='Piercing', ExpireWithoutImpact='Detonate')
        errors = validate_documents(documents, self.schemas)
        for field in ('Collision', 'ExpireWithoutImpact'):
            self.assertTrue(any('standard_rocket' in error and field in error and rocket[field] in error
                                for error in errors), errors)

    def test_cycle_across_projectile_ability_and_expiry_hook_reports_owners(self):
        documents = self.with_projectile_ability()
        projectiles = documents['projectile_definitions.yml']['ProjectileDefinitions']
        rocket = next(row for row in projectiles if row['Id'] == 'hazardous_rocket')
        rocket['Abilities'][0]['AbilityId'] = 'delayedExplosion'
        behaviours = documents['behaviour_definitions.yml']['BehaviourDefinitions']
        next(row for row in behaviours if row['Id'] == 'delayedExplosion')['OnExpireEffectId'] = 'launchRocket'
        errors = validate_documents(documents, self.schemas)
        for name in ('cycle', 'projectile_definitions.yml', 'hazardous_rocket', 'delayedExplosion', 'launchRocket'):
            self.assertTrue(any(name in error for error in errors), errors)

    def test_impact_and_ai_targeting_rejections_name_both_source_and_skill(self):
        documents = copy.deepcopy(self.documents)
        projectiles = documents['projectile_definitions.yml']['ProjectileDefinitions']
        standard = next(row for row in projectiles if row['Id'] == 'standard_rocket')
        standard['Abilities'] = [dict(AbilityId='salvageDrones', CooldownMs=0, Costs=[])]
        rocket = next(row for row in projectiles if row['Id'] == 'hazardous_rocket')
        rocket['Abilities'][0]['AbilityId'] = 'disruptiveExplosion'
        documents['enemies.yml']['Enemies'][0]['Abilities'] = [dict(AbilityId='psionic_drain', CooldownMs=0, Costs=[])]
        errors = validate_documents(documents, self.schemas)
        self.assertTrue(any('standard_rocket' in error and 'salvageDrones' in error for error in errors), errors)
        self.assertTrue(any('hazardous_rocket' in error and 'disruptiveExplosion' in error for error in errors), errors)
        self.assertTrue(any('alien_fighter' in error and 'psionic_drain' in error for error in errors), errors)

    def test_consumable_targets_follow_category_without_changing_shared_abilities(self):
        for category, key, allowed, invalid in (
                ('drone', 'repair_drone', ('shieldRecharge', 'launchRocket', 'salvageDrones'), ('shieldBlock',)),
                ('kit', 'health_kit', ('disrupted', 'raiseHealth'),
                 ('shieldBlock', 'salvageDrones', 'launchRocket', 'delayedExplosion'))):
            documents = self.with_projectile_ability()
            original = copy.deepcopy(documents['ability_definitions.yml'])
            path = f'items/{category}.yml'
            item = next(row for row in documents[path]['Items'] if row['Id'] == key)
            for skill in allowed + invalid + ('psionic_drain', 'shortRangeTeleport', 'cloak', 'disruptiveExplosion'):
                with self.subTest(category=category, skill=skill):
                    item['Abilities'][0]['AbilityId'] = skill
                    if category == 'drone' and skill == 'launchRocket':
                        item['Targets'] = ['Enemy']
                        item['AffectedTargets'] = ['Allied', 'Neutral']
                    else:
                        item.pop('AffectedTargets', None)
                    errors = validate_documents(documents, self.schemas)
                    if skill in allowed:
                        self.assertEqual([], errors)
                    else:
                        expected = (path, key, category, skill)
                        self.assertTrue(any(all(name in error for name in expected) for error in errors), errors)
            self.assertEqual(original, documents['ability_definitions.yml'])

    def test_ship_and_area_categories_follow_the_cast_and_its_nested_effects(self):
        documents = self.with_projectile_ability()
        abilities = {row['Id']: row for row in documents['ability_definitions.yml']['AbilityDefinitions']}
        abilities['raiseHealth']['Targets'] = ['Neutral', 'Enemy']
        abilities['delayedExplosion']['AffectedTargets'] = ['Self', 'Allied']
        abilities['launchRocket']['Targets'] = ['Self', 'Enemy']
        abilities['launchRocket']['AffectedTargets'] = []
        projectiles = documents['projectile_definitions.yml']['ProjectileDefinitions']
        next(row for row in projectiles if row['Id'] == 'hazardous_rocket')['Abilities'][0]['AbilityId'] = 'raiseHealth'
        self.assertEqual([], validate_documents(documents, self.schemas))
        for skill, field, value in (
                ('raiseHealth', 'Targets', []), ('raiseHealth', 'Targets', ['Ally']),
                ('raiseHealth', 'Targets', ['Enemy', 'Enemy']), ('raiseHealth', 'AffectedTargets', []),
                ('shieldBlock', 'Targets', ['Allied']), ('salvageDrones', 'Targets', ['Self']),
                ('psionic_drain', 'Targets', ['Enemy']), ('psionic_drain', 'AffectedTargets', []),
                ('delayedExplosion', 'AffectedTargets', None), ('launchRocket', 'AffectedTargets', None),
                ('disruptiveExplosion', 'Targets', ['Enemy']), ('disruptiveExplosion', 'AffectedTargets', []),
                ('disruptiveExplosion', 'AffectedTargets', None)):
            with self.subTest(skill=skill, field=field, value=value):
                original = abilities[skill].copy()
                if value is None:
                    del abilities[skill][field]
                else:
                    abilities[skill][field] = value
                errors = validate_documents(documents, self.schemas)
                self.assertTrue(any(skill in error for error in errors), errors)
                abilities[skill].clear()
                abilities[skill].update(original)

    def test_ability_stack_limit_only_applies_to_independent_stacks(self):
        documents = copy.deepcopy(self.documents)
        path = 'ability_definitions.yml'
        abilities = {row['Id']: row for row in documents[path]['AbilityDefinitions']}
        abilities['disruptiveExplosion']['StackingPolicy'] = dict(Mode='IndependentStacks', MaxStacks=1)
        abilities['infection']['StackingPolicy'] = dict(Mode='IndependentStacks', MaxStacks=64)
        abilities['psionic_drain'].pop('StackingPolicy')
        self.assertEqual([], validate_documents(documents, self.schemas))
        for invalid in ('Shared', {}, dict(MaxStacks=3), dict(Mode='Unknown'),
                        dict(Mode='RefreshDuration', MaxStacks=1), dict(Mode='Discard', MaxStacks=2),
                        dict(Mode='IndependentStacks', MaxStacks=1.5), dict(Mode='IndependentStacks', MaxStacks=0),
                        dict(Mode='IndependentStacks', MaxStacks=65), dict(Mode='Discard', Scope='global')):
            with self.subTest(invalid=invalid):
                abilities['infection']['StackingPolicy'] = invalid
                errors = schema_errors(documents[path], self.schemas['ability_schema.yml'], path)
                self.assertTrue(any('/StackingPolicy' in error for error in errors), errors)
        path = 'behaviour_definitions.yml'
        documents[path]['BehaviourDefinitions'][0]['Stacking'] = dict(Scope='PerTargetDefinition', Policy='Discard')
        self.assertTrue(schema_errors(documents[path], self.schemas['behaviour_schema.yml'], path))

    def test_behaviour_modifier_target_limit_is_optional_and_positive(self):
        path = 'behaviour_definitions.yml'
        schema = self.schemas['behaviour_schema.yml']
        document = copy.deepcopy(self.documents[path])
        infection = next(row for row in document['BehaviourDefinitions'] if row['Id'] == 'infection')
        modifier = infection['Modifiers'][0]
        modifier.pop('MaxPerTarget')
        self.assertEqual([], schema_errors(document, schema, path))
        for limit in (0, -0.5, '25%'):
            with self.subTest(limit=limit):
                modifier['MaxPerTarget'] = limit
                errors = schema_errors(document, schema, path)
                self.assertTrue(any('/Modifiers/0/MaxPerTarget' in error for error in errors), errors)

    def test_orb_requires_point_cast_area_blast_and_timed_behaviour(self):
        documents = copy.deepcopy(self.documents)
        effects = documents['effect_definitions.yml']['EffectDefinitions']
        orb = next(row for row in effects if row['Id'] == 'disruptiveExplosion')
        self.assertEqual('DeployOrb', orb['Kind'])
        for field, value in (('TargetingId', 'mechanical'), ('BehaviourId', 'energyStorageMalfunction'),
                             ('Speed', 1e-50), ('Speed', 2e19), ('DurationMs', 0), ('DurationMs', 3600001)):
            with self.subTest(field=field, value=value):
                original = orb[field]
                orb[field] = value
                errors = validate_documents(documents, self.schemas)
                self.assertTrue(any('disruptiveExplosion' in error for error in errors), errors)
                orb[field] = original
        behaviours = documents['behaviour_definitions.yml']['BehaviourDefinitions']
        next(row for row in behaviours if row['Id'] == 'infection')['OnExpireEffectId'] = orb['Id']
        errors = validate_documents(documents, self.schemas)
        self.assertTrue(any('disruptiveExplosion' in error and 'direct cast' in error for error in errors), errors)

    def test_items_allow_independent_blast_categories_only_when_an_area_exists(self):
        documents = copy.deepcopy(self.documents)
        items = {row['Id']: row for path, doc in documents.items() if path.startswith('items/')
                 for row in doc.get('Items', [])}
        drone = items['repair_drone']
        drone['Abilities'][0]['AbilityId'] = 'delayedExplosion'
        drone.update(Targets=['Neutral'], AffectedTargets=['Self', 'Enemy'])
        rocket = items['rocket_launcher_mk1']
        rocket.update(Targets=['Enemy', 'Neutral'], AffectedTargets=[])
        self.assertEqual([], validate_documents(documents, self.schemas))
        for item, field, value in (
                (drone, 'AffectedTargets', None), (rocket, 'AffectedTargets', None),
                (items['hercules_mk1'], 'AffectedTargets', ['Enemy']),
                (items['weapon_kit'], 'Targets', ['Self']), (items['mining_laser_mk1'], 'Targets', ['Enemy'])):
            with self.subTest(item=item['Id'], field=field):
                original = item.copy()
                if value is None:
                    del item[field]
                else:
                    item[field] = value
                errors = validate_documents(documents, self.schemas)
                self.assertTrue(any(item['Id'] in error and field in error for error in errors), errors)
                item.clear()
                item.update(original)

    def test_point_cast_areas_must_survive_single_precision_and_square_safely(self):
        documents = copy.deepcopy(self.documents)
        targeting = documents['targeting_definitions.yml']['TargetingDefinitions']
        for key, ability in (('area', 'psionic_drain'), ('mechanicalArea', 'disruptiveExplosion')):
            profile = next(row for row in targeting if row['Id'] == key)
            original = profile['Radius']
            for radius in (1e-50, 1e-25, 2e19):
                with self.subTest(profile=key, radius=radius):
                    profile['Radius'] = radius
                    errors = validate_documents(documents, self.schemas)
                    self.assertTrue(any(ability in error and key in error and 'Radius' in error
                                        for error in errors), errors)
            profile['Radius'] = original

    def test_excessive_depth_is_rejected_when_children_are_defined_first(self):
        documents = copy.deepcopy(self.documents)
        effects = documents['effect_definitions.yml']['EffectDefinitions']
        sequence = dict(DisplayName='Sequence', Description='Nested sequence', Kind='Sequence', ContinueOnFailure=True)
        child = 'restoreEnergy'
        for index in range(33):
            effects.append(dict(sequence, Id=f'nested{index}', EffectIds=[child]))
            child = effects[-1]['Id']
        errors = validate_documents(documents, self.schemas)
        self.assertTrue(any('32 levels' in error and 'nested' in error for error in errors), errors)

    def test_catalogue_reports_duplicate_ids_and_broken_references_across_documents(self):
        documents = copy.deepcopy(self.documents)
        documents['items/hull.yml']['Items'][0]['Id'] = documents['items/engine.yml']['Items'][0]['Id']
        documents['worlds/celestial_resources.yml']['Celestials'][0]['Resources'][0] = 'missing_resource'
        enemy = documents['enemies.yml']['Enemies'][0]
        enemy['Abilities'] = [dict(Costs=[], AbilityId='missingAbility', CooldownMs=10000)]
        enemy['Weapon']['DamageSource'] = 'unknown'
        errors = validate_documents(documents, self.schemas)
        for expected in ('duplicate items', 'missing_resource', 'missingAbility', 'unknown damage reference'):
            self.assertTrue(any(expected in error for error in errors), errors)

    def test_world_resources_must_be_resource_items(self):
        documents = copy.deepcopy(self.documents)
        documents['worlds/celestial_resources.yml']['Celestials'][0]['Resources'][0] = 'ion_thruster'
        documents['worlds/asteroids/asteroid_types.yml']['Types'][1]['ResourceItemId'] = 'ion_thruster'
        errors = validate_documents(documents, self.schemas)
        for field in ('Resources/0', 'ResourceItemId'):
            self.assertTrue(any(field in error and 'resource item' in error and 'ion_thruster' in error
                                for error in errors), errors)

    def test_asteroid_generation_and_ranges_follow_loader_bounds(self):
        documents = copy.deepcopy(self.documents)
        path = 'worlds/asteroids/asteroid_fields.yml'
        generation = documents[path]['Generation']
        generation['SystemFieldCount']['Max'] = 1
        fields = documents[path]['Fields']
        fields[1]['ExtentScale'] = fields[0]['ExtentScale']
        fields[0]['Families'][0] = fields[0]['Families'][1]
        documents['worlds/asteroids/asteroid_types.yml']['Types'][0]['Hardness']['Min'] = 1000
        errors = validate_documents(documents, self.schemas)
        for key in ('SystemFieldCount', 'ExtentScale', 'Families', 'Hardness'):
            self.assertTrue(any(key in error for error in errors), errors)
        generation.update(NoiseOctaves=9, ArmWidth=0, SpawnClearance=0, SystemFieldCount={'Min': 1, 'Max': 33})
        errors = schema_errors(documents[path], self.schemas[schema_for_path(path)], path)
        for key in ('NoiseOctaves', 'ArmWidth', 'SpawnClearance', 'SystemFieldCount'):
            self.assertTrue(any(key in error for error in errors), errors)

    def test_required_planets_use_eligible_types_from_definitions(self):
        documents = copy.deepcopy(self.documents)
        path = 'worlds/universe.yml'
        required = documents[path]['RequiredPlanets']
        rules = [rule for rule in reference_rules(documents) if rule['document'] == path]
        choices = {rule['path'][1]: rule['target_where']['in'] for rule in rules}
        self.assertIn('dark', choices['medium'])
        self.assertNotIn('sun', choices['medium'])
        self.assertEqual([], choices['large'])
        for size, name in (('medium', 'sun'), ('large', 'dark'), ('medium', 'unknown')):
            with self.subTest(size=size, name=name):
                documents[path]['RequiredPlanets'] = {**required, size: name}
                errors = validate_documents(documents, self.schemas)
                self.assertTrue(any('RequiredPlanets/' + size in error and name in error for error in errors), errors)

    def test_enemy_relations_and_resource_picker(self):
        documents = copy.deepcopy(self.documents)
        documents['enemies.yml']['Enemies'][0]['Abilities'] = [{'Costs': [], 'AbilityId': 'shieldCapacityBoost', 'CooldownMs': 10000}]
        refs = {ref.pointer: ref.target_kind for ref in describe_references(documents)
                if ref.document == 'enemies.yml'}
        self.assertEqual('abilities', refs['Enemies', 0, 'Abilities', 0, 'AbilityId'])
        self.assertEqual('ship_presentations', refs['Enemies', 0, 'PresentationId'])
        self.assertEqual('weapon_presentations', refs['Enemies', 0, 'Weapon', 'PresentationId'])
        self.assertEqual('damage', refs['Enemies', 0, 'Weapon', 'DamageSource'])
        self.assertEqual('items', refs['Enemies', 0, 'Drops', 0, 'ItemId'])
        rule = next(rule for rule in reference_rules(self.documents)
                    if rule['document'] == 'enemies.yml' and rule['path'] == ['**', 'ItemId'])
        self.assertEqual({'field': 'CategoryId', 'in': ['resource']}, rule['target_where'])

    def test_presentations_have_separate_pickers_and_references(self):
        ships = {'ship_definitions.yml', 'enemies.yml'}
        stations = {'space_station_definitions.yml'}
        weapons = {'items/light_weapon.yml', 'items/medium_weapon.yml', 'items/heavy_weapon.yml',
                   'items/turrets.yml', 'enemies.yml', 'effect_definitions.yml'}
        tools = {'items/mining_laser.yml', 'items/repairing_laser.yml'}
        for kind, expected, wrong_id in (('ship_presentations', ships, 'laser_standard'),
                                         ('space_station_presentations', stations, 'fighter'),
                                         ('weapon_presentations', weapons, 'shader'),
                                         ('tool_presentations', tools, 'smg_standard')):
            with self.subTest(kind=kind):
                documents = self.with_projectile_ability()
                rules = [rule for rule in reference_rules(documents) if rule['target_kind'] == kind]
                self.assertEqual(expected, {rule['document'] for rule in rules})
                for rule in rules:
                    if kind == 'ship_presentations':
                        root = 'Enemies' if rule['document'] == 'enemies.yml' else 'Ships'
                        self.assertEqual([root, '*', 'PresentationId'], rule['path'])
                    elif kind == 'space_station_presentations':
                        self.assertEqual(['SpaceStations', '*', 'PresentationId'], rule['path'])
                    elif rule['document'] == 'enemies.yml':
                        self.assertIn(rule['path'], (['Enemies', '*', 'Weapon', 'PresentationId'],
                                                     ['Enemies', '*', 'Turrets', '*', 'PresentationId']))
                    else:
                        self.assertEqual(['**', 'PresentationId'], rule['path'])
                refs = [ref for ref in describe_references(documents) if ref.target_kind == kind]
                self.assertEqual(expected, {ref.document for ref in refs})
                for ref in refs:
                    value_at(documents[ref.document], ref.pointer[:-1])['PresentationId'] = wrong_id
                errors = validate_documents(documents, self.schemas)
                self.assertEqual(len(refs), len(errors))
                self.assertTrue(all(f'unknown {kind} reference' in error for error in errors))

    def test_enemy_turrets_reference_presentations_and_match_mounts(self):
        documents = copy.deepcopy(self.documents)
        rules = [rule for rule in reference_rules(documents) if rule['document'] == 'enemies.yml']
        self.assertFalse(any('TurretIds' in rule['path'] for rule in rules))
        for field, kind in (('TurretPresentationId', 'turret_presentations'), ('PresentationId', 'weapon_presentations')):
            self.assertIn({'document': 'enemies.yml', 'path': ['Enemies', '*', 'Turrets', '*', field],
                           'target_kind': kind}, rules)
        enemy = next(row for row in documents['enemies.yml']['Enemies'] if row['Name'] == 'alien_destroyer')
        enemy['Turrets'].pop()
        enemy['Turrets'][0]['PresentationId'] = 'rocket_standard'
        errors = validate_documents(documents, self.schemas)
        for expected in ('one turret per TurretPoint', 'Tracer sprite'):
            self.assertTrue(any('alien_destroyer' in error and expected in error for error in errors), errors)

    def test_turret_picker_restricts_items_and_checks_mount_count(self):
        documents = copy.deepcopy(self.documents)
        station = next(row for row in documents['space_station_definitions.yml']['SpaceStations']
                       if row['Id'] == 'pirate_station_t2')
        rule = next(rule for rule in reference_rules(documents) if rule['document'] == 'space_station_definitions.yml'
                    and rule['path'] == ['**', 'TurretIds', '*'])
        self.assertEqual({'field': 'CategoryId', 'in': ['turret']}, rule['target_where'])
        station['TurretIds'] = ['laser_mk1']
        errors = validate_documents(documents, self.schemas)
        self.assertTrue(any('one turret per TurretPoint' in error for error in errors))
        self.assertTrue(any('laser_mk1 is not a turret' in error for error in errors))

    def test_explosion_and_sound_references_are_optional_and_use_the_correct_pickers(self):
        documents = copy.deepcopy(self.documents)
        rules = reference_rules(documents)
        for document, root, field, kind in (
                ('ship_presentations.yml', 'ShipPresentations', 'ExplosionId', 'explosions'),
                ('space_station_presentations.yml', 'SpaceStationPresentations', 'ExplosionId', 'explosions'),
                ('explosion_definitions.yml', 'ExplosionDefinitions', 'SoundId', 'sound_effects')):
            self.assertIn({'document': document, 'path': [root, '*', field], 'target_kind': kind}, rules)
            for row in documents[document][root]:
                row.pop(field, None)
        self.assertEqual([], validate_documents(documents, self.schemas))

    def test_ship_weapon_and_tool_sound_pickers_reject_unknown_sounds(self):
        documents = copy.deepcopy(self.documents)
        rules = reference_rules(documents)
        sounds = documents['sound_effects.yml']['ShipSounds']
        presentations = documents['weapon_presentations.yml']
        for root, values, fields in (
                ('ShipSounds', sounds, tuple(sounds)),
                ('WeaponPresentations', presentations['WeaponPresentations'][0],
                 ('FireSoundId', 'MetalImpactSoundId', 'ShieldImpactSoundId')),
                ('ToolPresentations', presentations['ToolPresentations'][0], ('PulseSoundId', 'MiningLoopSoundId'))):
            for field in fields:
                document = 'sound_effects.yml' if root == 'ShipSounds' else 'weapon_presentations.yml'
                path = ['**', field] if root == 'ShipSounds' else [root, '*', field]
                self.assertIn({'document': document, 'path': path, 'target_kind': 'sound_effects'}, rules)
                values[field] = 'missing_sound'
        errors = validate_documents(documents, self.schemas)
        self.assertEqual(len(sounds) + 5, len(errors), errors)
        self.assertTrue(all('unknown sound_effects reference' in error for error in errors))

    def test_engine_sound_pickers_validate_each_ship_presentation(self):
        documents = copy.deepcopy(self.documents)
        path = 'ship_presentations.yml'
        profiles = {row['Id']: row for row in documents[path]['ShipPresentations']}
        rules = reference_rules(documents)
        for field in ('EngineIdleId', 'EngineAcceleratingId', 'EngineCruisingId', 'EngineAfterburnerId'):
            self.assertIn({'document': path, 'path': ['ShipPresentations', '*', field],
                           'target_kind': 'sound_effects'}, rules)
            profiles['fighter_m'][field] = 'missing_sound'
        profiles['alien_fighter']['EngineCruisingId'] = 'missing_sound'
        errors = validate_documents(documents, self.schemas)
        self.assertEqual(5, len(errors), errors)
        self.assertTrue(all('unknown sound_effects reference' in error for error in errors))

    def test_sound_groups_require_distinct_resource_paths_and_valid_pitch_scales(self):
        path = 'sound_effects.yml'
        sound_path = 'res://test.wav'
        for field, value in (('SoundPaths', []), ('SoundPaths', ['test.wav']),
                             ('SoundPaths', [sound_path, sound_path]), ('PitchScales', [0])):
            with self.subTest(field=field, value=value):
                document = copy.deepcopy(self.documents[path])
                document['SoundEffects'][0][field] = value
                errors = schema_errors(document, self.schemas['sound_effects.schema.yml'], path)
                self.assertTrue(any(field in error for error in errors), errors)

    def test_weapon_presentation_requires_unique_ids_and_resource_paths(self):
        documents = copy.deepcopy(self.documents)
        profiles = documents['weapon_presentations.yml']['WeaponPresentations']
        profiles.append(profiles[0].copy())
        self.assertTrue(any('duplicate weapon_presentations' in e for e in validate_documents(documents, self.schemas)))
        for field in ('MuzzleShaderPath', 'TracerShaderPath'):
            with self.subTest(field=field):
                profiles[-1] = dict(profiles[0], Id='custom_profile', **{field: 'invalid'})
                self.assertTrue(any(field in e for e in validate_documents(documents, self.schemas)))

    def test_weapon_sprite_fields_are_checked_for_each_role(self):
        path = 'weapon_presentations.yml'
        for role in ('Muzzle', 'Impact', 'Tracer', 'Projectile'):
            with self.subTest(role=role):
                document = copy.deepcopy(self.documents[path])
                sprite = next(row[role] for row in document['WeaponPresentations'] if role in row)
                sprite['TexturePath'] = 'res://../outside.png'
                errors = schema_errors(document, self.schemas['weapon_presentations.schema.yml'], path)
                self.assertTrue(any(f'/{role}/TexturePath' in error for error in errors), errors)

    def test_explosion_and_projectile_sprites_must_fit_the_grid(self):
        documents = copy.deepcopy(self.documents)
        profiles = documents['weapon_presentations.yml']['WeaponPresentations']
        profile = next(row for row in profiles if row['Id'] == 'heavy_canon_standard')
        profile['Projectile'].update(Columns=3, Rows=2, FrameCount=7, Region=[0, 0, 95, 64])
        explosion = documents['explosion_definitions.yml']['ExplosionDefinitions'][0]
        explosion.update(Columns=2, Rows=3, FrameCount=7)
        errors = validate_documents(documents, self.schemas)
        self.assertTrue(any(explosion['Id'] in error and 'FrameCount' in error for error in errors), errors)
        for field in ('FrameCount', 'Region'):
            self.assertTrue(any('heavy_canon_standard.Projectile' in error and field in error for error in errors), errors)

    def test_enemy_ranges_are_positive_and_distinct_at_single_precision(self):
        documents = copy.deepcopy(self.documents)
        enemy = documents['enemies.yml']['Enemies'][0]
        for engage, retreat, field in ((1e-50, 900, 'engage_range'), (700, 690, 'retreat_range'),
                                       (700, 700, 'retreat_range'), (700, 700.000001, 'retreat_range')):
            with self.subTest(engage=engage, retreat=retreat):
                enemy.update(engage_range=engage, retreat_range=retreat)
                errors = validate_documents(documents, self.schemas)
                self.assertTrue(any(enemy['Name'] in error and field in error for error in errors), errors)

    def test_enemy_standby_condition_is_required(self):
        documents = copy.deepcopy(self.documents)
        conditions = documents['conditions.yml']['Conditions']
        conditions.remove(next(row for row in conditions if row['Id'] == 'enemyStandby'))
        errors = validate_documents(documents, self.schemas)
        self.assertTrue(any('conditions.yml' in error and 'enemyStandby' in error for error in errors), errors)

    def test_enemy_weapons_require_matching_projectile_sprites_and_blast_categories(self):
        documents = copy.deepcopy(self.documents)
        weapons = {row['Name']: row['Weapon'] for row in documents['enemies.yml']['Enemies']}
        weapons['alien_frigate']['AffectedTargets'] = ['Enemy']
        del weapons['alien_destroyer']['AffectedTargets']
        weapons['alien_destroyer']['PresentationId'] = 'laser_standard'
        weapons['alien_fighter']['PresentationId'] = 'rocket_standard'
        errors = validate_documents(documents, self.schemas)
        for ship, expected in (('alien_frigate', 'AffectedTargets'), ('alien_destroyer', 'AffectedTargets'),
                               ('alien_destroyer', 'Projectile sprite'), ('alien_fighter', 'Tracer sprite')):
            self.assertTrue(any(ship in error and expected in error for error in errors), errors)

    def test_enemy_weapon_supply_modes(self):
        document = copy.deepcopy(self.documents['enemies.yml'])
        enemy = document['Enemies'][0]
        base = {key: value for key, value in enemy['Weapon'].items()
                if key not in ('SupplyMode', 'AmmoCapacity', 'ReloadDuration')}
        cases = [
            ({}, False),
            (dict(SupplyMode='Unknown'), False),
            (dict(SupplyMode='Energy'), True),
            (dict(SupplyMode='Energy', AmmoCapacity=0, ReloadDuration=0), True),
            (dict(SupplyMode='Energy', AmmoCapacity=1), False),
            (dict(SupplyMode='Energy', ReloadDuration=1), False),
            (dict(SupplyMode='Energy', EnergyPerShot=-1), False),
            (dict(SupplyMode='Ammunition', AmmoCapacity=7, ReloadDuration=1500), True),
            (dict(SupplyMode='Ammunition', AmmoCapacity=7), False),
            (dict(SupplyMode='Ammunition', ReloadDuration=1500), False),
            (dict(SupplyMode='Ammunition', AmmoCapacity=0, ReloadDuration=1500), False),
            (dict(SupplyMode='Ammunition', AmmoCapacity=1.5, ReloadDuration=1500), False),
            (dict(SupplyMode='Ammunition', AmmoCapacity=7, ReloadDuration=0), False),
        ]
        for supply, valid in cases:
            with self.subTest(supply=supply):
                enemy['Weapon'] = {**base, **supply}
                errors = schema_errors(document, self.schemas['enemies.schema.yml'], 'enemies.yml')
                self.assertEqual(not errors, valid, errors)

    def test_enemy_energy_budget_is_independent_of_weapons_and_shield_cost(self):
        documents = copy.deepcopy(self.documents)
        enemy = next(row for row in documents['enemies.yml']['Enemies'] if row['Name'] == 'alien_frigate')
        enemy.update(EnergyRegenerationPerSecond=0, EnergyPerShieldPoint=0)
        self.assertEqual([], validate_documents(documents, self.schemas))
        enemy.update(ShieldCapacity=0, ShieldRegenerationPerSecond=0, ShieldRecoveryPerSecond=0, DownTime=0)
        self.assertEqual([], validate_documents(documents, self.schemas))
        enemy['Turrets'][0]['EnergyPerShot'] = -1
        enemy['EnergyRegenerationPerSecond'] = -1
        errors = validate_documents(documents, self.schemas)
        for field in ('EnergyPerShot', 'EnergyRegenerationPerSecond'):
            self.assertTrue(any('alien_frigate' in error and field in error for error in errors), errors)

    def test_station_uses_net_energy_and_independent_shield_rates(self):
        path = 'space_station_definitions.yml'
        schema = self.schemas[schema_for_path(path)]
        document = copy.deepcopy(self.documents[path])
        station = next(row for row in document['SpaceStations'] if row['Id'] == 'pirate_station_t2')
        station.update(EnergyRegenerationPerSecond=0, ShieldRecoveryPerSecond=17.5, EnergyPerShieldPoint=0)
        self.assertEqual([], schema_errors(document, schema, path))
        station.update(EnergyRegenerationPerSecond=-1, EnergyStorage=-1, ShieldRegenerationPerSecond=0,
                       ShieldRecoveryPerSecond=0, EnergyPerShieldPoint=-1)
        errors = schema_errors(document, schema, path)
        for field in ('EnergyRegenerationPerSecond', 'EnergyStorage', 'ShieldRegenerationPerSecond',
                      'ShieldRecoveryPerSecond', 'EnergyPerShieldPoint'):
            self.assertTrue(any(field in error for error in errors), errors)
        station.update(EnergyRegenerationPerSecond=0, EnergyStorage=0, ShieldCapacity=0, EnergyPerShieldPoint=0, DownTime=0)
        self.assertEqual([], schema_errors(document, schema, path))
        station.update(EnergyProduction=1, EnergyConsumption=0, RechargeTime=1000, ShieldRecoveryPerSecond=1)
        errors = schema_errors(document, schema, path)
        for field in ('EnergyProduction', 'EnergyConsumption', 'RechargeTime', 'ShieldRecoveryPerSecond'):
            self.assertTrue(any(field in error for error in errors), errors)

    def test_engine_requires_a_nonnegative_afterburner_cost(self):
        path = 'items/engine.yml'
        schema = self.schemas[schema_for_path(path)]
        document = copy.deepcopy(self.documents[path])
        engine = document['Items'][0]
        field = 'AfterBurnerEnergyConsumption'
        engine[field] = 0
        self.assertEqual([], schema_errors(document, schema, path))
        engine[field] = -1
        self.assertTrue(any(field in error for error in schema_errors(document, schema, path)))
        del engine[field]
        self.assertTrue(any(field in error for error in schema_errors(document, schema, path)))

    def test_shield_generator_requires_positive_regeneration_and_allows_free_regeneration(self):
        path = 'items/shield_generator.yml'
        schema = self.schemas[schema_for_path(path)]
        document = copy.deepcopy(self.documents[path])
        generator = document['Items'][0]
        generator.update(EnergyPerShieldPoint=0, ShieldRecoveryPerSecond=12.5)
        self.assertEqual([], schema_errors(document, schema, path))
        generator.update(ShieldRegenerationPerSecond=0, ShieldRecoveryPerSecond=0, EnergyPerShieldPoint=-1)
        errors = schema_errors(document, schema, path)
        for field in ('ShieldRegenerationPerSecond', 'ShieldRecoveryPerSecond', 'EnergyPerShieldPoint'):
            self.assertTrue(any(field in error for error in errors), errors)
        del generator['ShieldRecoveryPerSecond']
        self.assertTrue(any('ShieldRecoveryPerSecond' in error for error in schema_errors(document, schema, path)))

    def test_enemy_schema_reports_invalid_stats_abilities_drops_and_weapon(self):
        document = copy.deepcopy(self.documents['enemies.yml'])
        enemy = document['Enemies'][0]
        del enemy['Mass']
        enemy.update(ShieldCapacity=0, ShieldRegenerationPerSecond=1, ShieldRecoveryPerSecond=1,
                     EnergyPerShieldPoint=1, DownTime=1, Equipment=[])
        enemy['Abilities'] = [dict(Costs=[], AbilityId='shieldCapacityBoost', CooldownMs=-1)]
        enemy['Drops'][0]['Quantity'] = 1.5
        enemy['Weapon'].update(AttackSpeed=0, SpreadDegrees=181)
        errors = schema_errors(document, self.schemas['enemies.schema.yml'], 'enemies.yml')
        for field in ('Mass', 'DownTime', 'ShieldRegenerationPerSecond', 'ShieldRecoveryPerSecond',
                      'EnergyPerShieldPoint', 'Equipment', 'CooldownMs', 'Quantity', 'AttackSpeed', 'SpreadDegrees'):
            self.assertTrue(any(field in error for error in errors), errors)

    def test_spawning_limits_allow_a_shared_cap_and_require_distinct_ids(self):
        documents = copy.deepcopy(self.documents)
        definitions = documents['spawning_definition.yml']['SpawningDefinitions']
        definition = next(row for row in definitions if row['Id'] == 'pirate_t2')
        entries = definition['Spawnings']
        definition['MaxSpawned'] = len(entries)
        self.assertLess(definition['MaxSpawned'], sum(entry['MaxSpawned'] for entry in entries))
        self.assertEqual([], validate_documents(documents, self.schemas))

        definition['MaxSpawned'] -= 1
        entries[1]['SpawningId'] = entries[0]['SpawningId']
        entries[2]['Count'] = entries[2]['MaxSpawned'] + 1
        errors = validate_documents(documents, self.schemas)
        for message in ('MaxSpawned must be at least', 'duplicate SpawningId', 'Count must not exceed'):
            self.assertTrue(any('pirate_t2' in error and message in error for error in errors), errors)

    def test_spawning_references_require_a_definition_and_an_enemy(self):
        documents = copy.deepcopy(self.documents)
        station = next(row for row in documents['space_station_definitions.yml']['SpaceStations']
                       if row['Id'] == 'pirate_station_t1')
        station['SpawningDefinitionId'] = 'unknown'
        documents['spawning_definition.yml']['SpawningDefinitions'][0]['Spawnings'][0]['ShipId'] = 'fighter'
        errors = validate_documents(documents, self.schemas)
        for message in ('unknown spawning_definitions reference', 'unknown enemies reference'):
            self.assertTrue(any(message in error for error in errors), errors)

    def test_enemy_names_abilities_and_resource_drops_require_unique_keys(self):
        documents = copy.deepcopy(self.documents)
        enemy = documents['enemies.yml']['Enemies'][0]
        documents['ship_definitions.yml']['Ships'][0]['Name'] = enemy['Name']
        enemy['Abilities'] = [dict(Costs=[], AbilityId='shieldCapacityBoost', CooldownMs=ms) for ms in (10000, 20000)]
        enemy['Drops'] = [dict(ItemId='iron_ore', Quantity=1), dict(ItemId='iron_ore', Quantity=2),
                          dict(ItemId='ion_thruster', Quantity=1)]
        errors = validate_documents(documents, self.schemas)
        for message in ('duplicate ship name', 'duplicate ability', 'duplicate drop', 'requires a resource item'):
            self.assertTrue(any(message in error for error in errors), errors)

    def test_enemy_drop_limit_counts_stacks_across_resources(self):
        documents = copy.deepcopy(self.documents)
        drops = [{'ItemId': 'iron_ore', 'Quantity': 25 * 16383}, {'ItemId': 'lithium_ore', 'Quantity': 1}]
        documents['enemies.yml']['Enemies'][0]['Drops'] = drops
        self.assertEqual([], validate_documents(documents, self.schemas))
        drops[0]['Quantity'] += 1
        self.assertTrue(any('loot stacks' in error for error in validate_documents(documents, self.schemas)))

    def test_schema_failure_precedes_reference_traversal(self):
        documents = copy.deepcopy(self.documents)
        documents['loadouts/loadouts.yml']['Loadouts'][0]['SelectedAbilities'] = 42
        self.assertTrue(validate_documents(documents, self.schemas))

    def test_equipment_tier_relations_do_not_include_quality_slot_tiers(self):
        references = [r for r in describe_references(self.documents) if r.target_kind == 'equipment_tiers']
        equipment = [item for document in self.documents.values() for item in document.get('Items', []) if 'Tier' in item]
        self.assertCountEqual([item['Tier'] for item in equipment], [r.target_key for r in references])
        self.assertEqual(set(range(1, 6)), {r.target_key for r in references})
        self.assertTrue(all(type(r.target_key) is int and r.pointer[0] == 'Items' for r in references))
        rules = [r for r in reference_rules(self.documents) if r['target_kind'] == 'equipment_tiers']
        self.assertTrue(all(r['path'] == ['Items', '*', 'Tier'] for r in rules))
        self.assertFalse(any('quality' in r['document'] for r in rules))
        kinds = {e.kind for e in describe_entities(self.documents)}
        self.assertTrue({'modifiers', 'equipment_tiers', 'equipment_categories', 'shard_qualities', 'stardust_qualities'} <= kinds)

    def test_only_export_version_can_advance_within_the_current_major(self):
        path = 'items/engine.yml'
        schema = self.schemas[schema_for_path(path)]
        document = dict(self.documents[path], Version='6.12')
        self.assertEqual([], schema_errors(document, schema, path))
        for field, value in (('Version', '5.0'), ('Version', '7.0'), ('Version', '6.0\n'), ('Version', 6),
                             ('SchemaVersion', '5.0'), ('SchemaVersion', '6.12')):
            with self.subTest(field=field, value=value):
                errors = schema_errors(dict(document, **{field: value}), schema, path)
                self.assertTrue(any(field in error for error in errors), errors)

    def test_form_and_database_agree_on_integer_counts_and_tiers(self):
        cases = [
            ('enemies.yml', ('Enemies', 0, 'Tier')),
            ('items/engine.yml', ('Items', 0, 'Tier')),
            ('equipment_tier_definitions.yml', ('EquipmentTierDefinitions', 0, 'ShardSlots')),
            ('equipment_tier_definitions.yml', ('EquipmentTierDefinitions', 0, 'StardustSlots')),
            ('shard_quality_definitions.yml', ('ShardQualityDefinitions', 0, 'ModifierSlots', 0, 'Tier')),
            ('stardust_quality_definitions.yml', ('StardustQualityDefinitions', 0, 'ModifierSlots', 0, 'Slots')),
            ('items/shard_definitions.yml', ('ShardDefinitions', 0, 'BaseValue')),
            ('items/shard_definitions.yml', ('ShardDefinitions', 0, 'StackLimit')),
        ]
        for path, pointer in cases:
            schema = self.schemas[schema_for_path(path)]
            candidate = copy.deepcopy(self.documents[path])
            row = value_at(candidate, pointer[:-1])
            row.pop('CanStack', None)
            for value in (2, 1.5, 2.0, True, '2', -1):
                with self.subTest(path=path, field=pointer[-1], value=value):
                    row[pointer[-1]] = value
                    valid = type(value) is int and value == 2
                    errors = schema_errors(candidate, schema, path)
                    self.assertEqual(not errors, valid, errors)
                    self.assertEqual(schema_valid(encode(schema), encode(candidate)), valid)

    def test_form_schema_validation_rejects_nonfinite_modifier_values(self):
        path = 'modifier_definitions.yml'
        for value in (float('nan'), float('inf'), -float('inf')):
            with self.subTest(value=value):
                candidate = copy.deepcopy(self.documents[path])
                candidate['ModifierDefinitions'][0]['TierValues'][0] = value
                self.assertTrue(schema_errors(candidate, self.schemas['modifier_definitions.schema.yml'], path))

    def test_every_schema_requires_current_version_and_supported_dialect(self):
        path = 'items/item_schema.yml'
        invalid = copy.deepcopy(self.schemas[path])
        invalid['properties']['Version']['type'] = 'invalid_type'
        for schema in (dict(self.schemas[path], Version='5.0'), dict(self.schemas[path], Version='6.1'), invalid,
                       {**self.schemas[path], '$schema': 'https://json-schema.org/draft/2020-12/schema'}):
            errors = validate_documents({}, {path: schema})
            self.assertTrue(any(path in error for error in errors), errors)

    def test_modifier_source_and_quality_rules(self):
        cases = [
            ('items/shard_definitions.yml', ('ShardDefinitions', 0, 'OfferedModifierIds', 0), 'weapon_damage_increased'),
            ('items/stardust_definition.yml', ('StardustDefinitions', 0, 'OfferedModifierIds', 0), 'weapon_damage_flat'),
            ('items/shard_definitions.yml', ('ShardDefinitions', 0, 'OfferedModifierIds', 0), 'missing_modifier'),
            ('items/equipment_category_definitions.yml', ('EquipmentCategoryDefinitions', 1, 'AdditionalModifierIds', 0), 'missing_modifier'),
            ('shard_quality_definitions.yml', ('ShardQualityDefinitions', 0, 'ModifierSlots', 0, 'Tier'), 3),
            ('shard_quality_definitions.yml', ('ShardQualityDefinitions', 2, 'ModifierSlots', 1, 'Tier'), 1),
        ]
        for document, pointer, value in cases:
            with self.subTest(document=document, pointer=pointer, value=value):
                documents = copy.deepcopy(self.documents)
                value_at(documents[document], pointer[:-1])[pointer[-1]] = value
                self.assertTrue(validate_documents(documents, self.schemas))

    def test_station_upgrades_and_ingredient_quality_references(self):
        refs = describe_references(self.documents)
        self.assertTrue(any(r.document == 'space_station_definitions.yml' and r.target_kind == 'equipment_categories'
                            and r.target_key == 'weapon' for r in refs))
        rules = reference_rules(self.documents)
        for item_id, kind in (('pale_cyan_shard', 'shard_qualities'), ('red_stardust', 'stardust_qualities')):
            self.assertTrue(any(r.target_kind == kind and r.pointer[-1] == 'QualityId' for r in refs))
            self.assertTrue(any(r['target_kind'] == kind and r['when'] == {'sibling': 'ItemId', 'equals': item_id}
                                for r in rules))
        for item_id, quality in (('pale_cyan_shard', 'radiant'), ('red_stardust', 'pristine'), ('laser_mk2', 'pristine')):
            documents = copy.deepcopy(self.documents)
            documents['loadouts/starting_inventories.yml']['StartingInventories'][0]['Items'] = [
                {'ItemId': item_id, 'QualityId': quality, 'Quantity': 1}]
            self.assertTrue(validate_documents(documents, self.schemas))

    def test_ingredient_modifier_choices_match_operation_constraints(self):
        rules = reference_rules(self.documents)
        for document, operation in (('items/shard_definitions.yml', 'Flat'),
                                    ('items/stardust_definition.yml', 'Increased')):
            rule = next(rule for rule in rules if rule['document'] == document
                        and rule['path'] == ['**', 'OfferedModifierIds', '*'])
            self.assertEqual('modifiers', rule['target_kind'])
            self.assertEqual({'field': 'Operation', 'equals': operation}, rule['target_where'])
        category_rule = next(rule for rule in rules
                             if rule['document'] == 'items/equipment_category_definitions.yml'
                             and rule['path'] == ['**', 'AdditionalModifierIds', '*'])
        self.assertNotIn('target_where', category_rule)

    def test_equipment_category_and_quality_capacity_rules(self):
        documents = copy.deepcopy(self.documents)
        categories = documents['items/item_category_definitions.yml']['Categories']
        next(c for c in categories if c['Id'] == 'shard')['EquipmentCategoryId'] = 'hull'
        self.assertTrue(any('only for equipment categories' in e for e in validate_documents(documents, self.schemas)))
        documents = copy.deepcopy(self.documents)
        documents['shard_quality_definitions.yml']['ShardQualityDefinitions'][0]['ModifierSlots'] = [
            {'Tier': 1, 'Slots': 2147483647}, {'Tier': 2, 'Slots': 1}]
        self.assertTrue(any('total modifier slots' in e for e in validate_documents(documents, self.schemas)))


if __name__ == '__main__':
    unittest.main()
