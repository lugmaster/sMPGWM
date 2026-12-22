from tools.game_data_designer.errors import DesignerError
from tools.game_data_designer.tests.database import StoreTest


class RuntimeRuleTests(StoreTest):
    def test_recipe_output_components_and_duration(self):
        path = 'crafting/crafting_recipe_definitions.yml'
        document = self.store.get_document(path)
        recipes = {row['Id']: row for row in document['CraftingRecipeDefinitions']}
        recipe = recipes['hydrogen_recipe']
        recipe['CategoryId'] = 'resource'
        recipe['ProductionTime'] = 1e308
        recipe['RequiredComponents'].extend([
            {'ItemId': 'mixed_gases', 'Quantity': 2},
            {'ItemId': 'hydrogen', 'Quantity': 1},
            {'ItemId': 'ion_thruster', 'Quantity': 1},
        ])
        recipes['oxygen_recipe']['Output']['ItemId'] = 'iron_ore'
        errors = self.store.validate_document(path, document)['errors']
        for expected in ('hydrogen_recipe: CategoryId', 'hydrogen_recipe: ProductionTime',
                         'duplicate required component mixed_gases', 'output item cannot be a required component',
                         'required component ion_thruster', 'oxygen_recipe: resources cannot be crafted'):
            self.assertTrue(any(expected in error for error in errors), errors)

    def test_additional_outputs_must_be_distinct_craftable_items_outside_the_inputs(self):
        path = 'crafting/crafting_recipe_definitions.yml'
        document = self.store.get_document(path)
        recipe = next(r for r in document['CraftingRecipeDefinitions'] if r['Id'] == 'water_electrolysis_recipe')
        for item, expected in (('hydrogen', 'duplicate output hydrogen'), ('water', 'output item cannot be'),
                               ('iron_ore', 'resources cannot be crafted'), ('laser_turret_mk1', 'mounted turrets'),
                               ('unknown_byproduct', 'unknown items reference')):
            with self.subTest(item=item):
                recipe['AdditionalOutputs'][0]['ItemId'] = item
                errors = self.store.validate_document(path, document)['errors']
                self.assertTrue(any(expected in error for error in errors), errors)

    def test_removing_electrolysis_byproduct_creates_a_second_hydrogen_producer(self):
        path = 'crafting/crafting_recipe_definitions.yml'
        document = self.store.get_document(path)
        recipe = next(r for r in document['CraftingRecipeDefinitions'] if r['Id'] == 'water_electrolysis_recipe')
        del recipe['AdditionalOutputs']
        with self.assertRaisesRegex(DesignerError, 'refinery_station.*hydrogen_recipe.*water_electrolysis_recipe.*hydrogen'):
            self.store.put_document(path, document)

        stations = self.store.get_document('space_station_definitions.yml')
        by_id = {row['Id']: row for row in stations['SpaceStations']}
        by_id['refinery_station']['CraftingRecipeIds'].remove(recipe['Id'])
        by_id['manufacturing_station']['CraftingRecipeIds'].append(recipe['Id'])
        self.store.put_document('space_station_definitions.yml', stations)
        self.assertEqual([], self.store.validate_document(path, document)['errors'])

    def test_station_rejects_indirect_crafting_cycles(self):
        path = 'crafting/crafting_recipe_definitions.yml'
        document = self.store.get_document(path)
        recipe = next(r for r in document['CraftingRecipeDefinitions'] if r['Id'] == 'hydrogen_recipe')
        recipe['RequiredComponents'][0]['ItemId'] = 'water'
        with self.assertRaisesRegex(DesignerError, 'refinery_station.*cycle.*hydrogen.*water'):
            self.store.put_document(path, document)

    def test_duplicate_starting_inventory_item_rejected_even_with_different_quality(self):
        path = 'loadouts/starting_inventories.yml'
        document = self.store.get_document(path)
        document['StartingInventories'][0]['Items'] = [
            {'ItemId': 'pale_cyan_shard', 'QualityId': quality, 'Quantity': 1}
            for quality in ('pristine', 'ordinary')]
        with self.assertRaisesRegex(DesignerError, 'duplicate ItemId pale_cyan_shard'):
            self.store.put_document(path, document)

    def test_inventory_capacity_counts_partial_stacks_and_unstackable_items(self):
        path = 'loadouts/starting_inventories.yml'
        document = self.store.get_document(path)
        cargo = document['StartingInventories'][0]['Items']
        cargo.extend([{'ItemId': 'iron_ore', 'Quantity': 4094 * 25},
                      {'ItemId': 'ion_thruster', 'Quantity': 2}])
        self.assertEqual([], self.store.validate_document(path, document)['errors'])
        cargo[0]['Quantity'] += 1
        with self.assertRaisesRegex(DesignerError, '4096 stacks'):
            self.store.put_document(path, document)

    def test_equipment_cannot_stack_directly_or_by_category(self):
        path = 'items/engine.yml'
        engines = self.store.get_document(path)
        engines['Items'][0]['CanStack'] = True
        with self.assertRaisesRegex(DesignerError, 'ion_thruster: equipment cannot stack'):
            self.store.put_document(path, engines)
        engines['Items'][0]['CanStack'] = False
        self.store.put_document(path, engines)
        path = 'items/item_category_definitions.yml'
        categories = self.store.get_document(path)
        next(row for row in categories['Categories'] if row['Id'] == 'engine')['StackLimit'] = 2
        errors = self.store.validate_document(path, categories)['errors']
        self.assertTrue(any('impuls_thruster: equipment cannot stack' in error for error in errors), errors)
        self.assertFalse(any('ion_thruster' in error for error in errors), errors)

    def test_station_loadout_keeps_all_three_required_ids(self):
        path = 'loadouts/station_loadout.yml'
        document = self.store.get_document(path)
        for row in document['StationLoadouts']:
            row['Id'] += '_new'
        errors = self.store.validate_document(path, document)['errors']
        for key in ('basic', 'advanced', 'superior'):
            self.assertTrue(any('missing required station loadout ' + key in error for error in errors), errors)

    def test_trading_policy_allows_equal_rates_but_not_inverted_rates(self):
        path = 'trading_policy.yml'
        policy = self.store.get_document(path)
        policy['TraderSellBasisPoints'] = policy['TraderBuyBasisPoints']
        self.assertEqual([], self.store.validate_document(path, policy)['errors'])
        policy['TraderSellBasisPoints'] -= 1
        with self.assertRaisesRegex(DesignerError, 'TraderBuyBasisPoints must not exceed TraderSellBasisPoints'):
            self.store.put_document(path, policy)

    def test_provided_ship_collider_must_be_simple_after_conversion_to_float(self):
        path = 'ship_presentations.yml'
        document = self.store.get_document(path)
        ship = document['ShipPresentations'][0]
        ship['ColliderType'] = 'provided'
        ship['ColliderPoints'] = [[0, 0], [1, 0], [2, 0], [2, 2], [1, 1], [0, 2]]
        self.assertEqual([], self.store.validate_document(path, document)['errors'])
        for points in ([[0, 0], [1, 1], [2, 2]],
                       [[0, 0], [2, 0], [1, 0], [0, 2]],
                       [[0, 0], [3, 3], [0, 2], [2, 0]],
                       [[0, 0], [1, 0], [1.00000001, 0], [0, 1]]):
            with self.subTest(points=points):
                ship['ColliderPoints'] = points
                with self.assertRaisesRegex(DesignerError, 'ColliderPoints'):
                    self.store.put_document(path, document)

    def test_station_collider_must_be_generated(self):
        path = 'space_station_presentations.yml'
        document = self.store.get_document(path)
        document['SpaceStationPresentations'][0]['Collider'] = 'provided'
        with self.assertRaisesRegex(DesignerError, 'Collider'):
            self.store.put_document(path, document)
