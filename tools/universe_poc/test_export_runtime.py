import copy
import json
from pathlib import Path
import re
import tempfile
import unittest

from export_runtime import COLLECTION, REVISION, export, runtime_document, yaml_lines


class RuntimeExportTests(unittest.TestCase):
    def setUp(self):
        self.workshop = Path(__file__).resolve().parent
        self.revision_path = Path('tools/universe_poc/orb_collections') / COLLECTION / 'revisions' / (REVISION + '.json')
        self.revision = json.loads((self.workshop.parents[1] / self.revision_path).read_text())
        self.collection = self.revision['content']

    def test_current_catalogue_preserves_authored_names_by_id(self):
        document = runtime_document(self.collection)
        self.assertEqual(set(document), {'version', 'orbs'})
        self.assertEqual(document['version'], 1)
        self.assertEqual(len(document['orbs']), len(self.collection['orb_presets']))
        runtime_text = (self.workshop.parents[1] / 'sMPGWM.Game/assets/game_data/world/celestial_definitions.yml').read_text()
        runtime_names = dict(re.findall(r'- id: "([^"]+)"\n\s+name: "([^"]+)"', runtime_text))
        for orb, source in zip(document['orbs'], sorted(self.collection['orb_presets'], key=lambda p: p['orb_preset_id'])):
            header = json.loads((self.workshop / 'orb_presets' / source['orb_preset_id'] / 'preset.json').read_text())
            self.assertEqual(orb['name'], header['name'])
            self.assertEqual(orb['name'], runtime_names[orb['id']])

    def test_shared_scene_types_keep_distinct_names_colors_and_sizes(self):
        collection = copy.deepcopy(self.collection)
        first = collection['orb_presets'][0]
        second = copy.deepcopy(first)
        second.update(orb_preset_id='f' * 32, name='Different lava world', color_preset_id='second-color')
        collection['orb_presets'] = [first, second]
        collection['colors']['second-color'] = {'rgba': ['#010203ff']}
        collection['member_sizes'][second['orb_preset_id']] = ['small']
        document = runtime_document(collection)
        original, variant = document['orbs']
        self.assertEqual(original['scene_type'], variant['scene_type'])
        self.assertEqual(original['scene'], variant['scene'])
        self.assertNotEqual(original['id'], variant['id'])
        self.assertNotEqual(original['name'], variant['name'])
        self.assertNotEqual(original['colors'], variant['colors'])
        self.assertEqual(variant['sizes'], ['small'])

    def test_rejects_missing_or_blank_names(self):
        for invalid in [None, '', '  ', 42]:
            with self.subTest(invalid=invalid):
                collection = copy.deepcopy(self.collection)
                collection['orb_presets'][0]['name'] = invalid
                with self.assertRaises(ValueError):
                    runtime_document(collection)

    def test_rejects_duplicate_ids(self):
        collection = copy.deepcopy(self.collection)
        collection['orb_presets'].append(copy.deepcopy(collection['orb_presets'][0]))
        with self.assertRaises(ValueError):
            runtime_document(collection)

    def test_export_writes_only_current_orb_catalogue(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            revision = root / self.revision_path
            revision.parent.mkdir(parents=True)
            revision.write_text(json.dumps(self.revision))
            data = root / 'sMPGWM.Game/assets/game_data/world'
            data.mkdir(parents=True)
            (data / 'universe.yml').write_text('universe settings stay unchanged')
            export(root)
            self.assertEqual((data / 'celestial_definitions.yml').read_text(),
                             '\n'.join(yaml_lines(runtime_document(self.collection))) + '\n')
            self.assertEqual((data / 'universe.yml').read_text(), 'universe settings stay unchanged')
            self.assertFalse((root / 'sMPGWM.Tests').exists())


if __name__ == '__main__':
    unittest.main()
