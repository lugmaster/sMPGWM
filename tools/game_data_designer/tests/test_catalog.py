import copy
import os
from pathlib import Path
import unittest

import yaml

from tools.game_data_designer.catalog import describe_collections, describe_entities, describe_references, value_at
from tools.game_data_designer.validation import validate_documents


class CatalogTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        root = Path(os.environ.get('DESIGNER_SEED', Path(__file__).resolve().parents[3] / 'sMPGWM.Game/assets/game_data'))
        cls.documents = {}
        cls.schemas = {}
        for path in root.rglob('*.yml'):
            target = cls.schemas if 'schema' in path.name else cls.documents
            target[path.relative_to(root).as_posix().split("/", 1)[1]] = yaml.safe_load(path.read_text(encoding='utf-8-sig'))

    def test_bundled_documents_and_all_reference_pointers_are_valid(self):
        self.assertEqual([], validate_documents(self.documents, self.schemas))
        self.assertEqual(41, len(self.documents))
        self.assertEqual(42, len(self.schemas))
        for reference in describe_references(self.documents):
            self.assertEqual(reference.target_key, value_at(self.documents[reference.document], reference.pointer))

    def test_collection_metadata_points_to_editable_lists(self):
        for collection in describe_collections(self.documents):
            self.assertIsInstance(value_at(self.documents[collection.document], collection.pointer), list)
        for entity in describe_entities(self.documents):
            self.assertEqual(entity.key, value_at(self.documents[entity.document], entity.pointer)[entity.key_field])

    def test_references_cover_nested_gameplay_and_worlds(self):
        kinds = {reference.target_kind for reference in describe_references(self.documents)}
        self.assertTrue({'items', 'effects', 'abilities', 'conditions', 'categories', 'stats', 'tabs',
                         'recipes', 'asteroid_types', 'asteroid_atlases', 'asteroid_archetypes',
                         'asteroid_images', 'inventories', 'celestial_types'}.issubset(kinds))

    def test_missing_world_resource_is_rejected(self):
        documents = copy.deepcopy(self.documents)
        documents['worlds/celestial_resources.yml']['Celestials'][0]['Resources'][0] = 'missing_resource'
        errors = validate_documents(documents, self.schemas)
        self.assertTrue(any('missing_resource' in error for error in errors))

    def test_duplicate_item_across_files_is_rejected(self):
        documents = copy.deepcopy(self.documents)
        documents['items/hull.yml']['Items'][0]['Id'] = documents['items/engine.yml']['Items'][0]['Id']
        self.assertTrue(any('duplicate items' in error for error in validate_documents(documents, self.schemas)))

    def test_schema_failure_precedes_reference_traversal(self):
        documents = copy.deepcopy(self.documents)
        documents['loadouts/loadouts.yml']['Loadouts'][0]['SelectedAbilities'] = 42
        self.assertTrue(validate_documents(documents, self.schemas))

    def test_renaming_celestial_type_updates_visual_and_universe_usages(self):
        references = describe_references(self.documents)
        matching = [reference for reference in references
                    if reference.target_kind == 'celestial_types' and reference.target_key == 'dark']
        self.assertEqual({'worlds/universe.yml', 'worlds/celestial_definitions.yml'},
                         {reference.document for reference in matching})

    def test_consumable_hotbar_key_is_an_item_reference(self):
        documents = copy.deepcopy(self.documents)
        documents['loadouts/loadouts.yml']['Loadouts'][0]['SelectedAbilities'] = [
            {'AbilityId': 'someAbility', 'Kind': 'Consumable', 'Key': 'someItem'}]
        references = describe_references(documents)
        self.assertTrue(any(reference.target_kind == 'items' and reference.target_key == 'someItem'
                            for reference in references))


if __name__ == '__main__':
    unittest.main()
