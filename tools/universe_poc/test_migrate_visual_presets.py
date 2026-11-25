from copy import deepcopy
import json
from pathlib import Path
import shutil
import tempfile
import unittest

from migrate_visual_presets import migrate
from orb_editor.orb_model import color_identity, validate_collection
from orb_editor.preset_store import digest, encode


class VisualPresetMigrationTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        source = Path(__file__).parent / 'orb_editor'
        shutil.copytree(source / 'defaults', self.root / 'orb_editor/defaults')
        shutil.copy(source / 'collection_types.json', self.root / 'orb_editor/collection_types.json')
        self.catalogue = {item['id']: item for item in json.loads((source / 'collection_types.json').read_bytes())}
        bundle_path = self.root / 'orb_editor/defaults/orb_collection.json'
        bundle = json.loads(bundle_path.read_bytes())
        content = bundle['content']
        for orb in content['orb_presets']:
            selected = orb.pop('color_preset_id', None)
            if 'tuples' not in orb:
                orb['tuples'] = [{'frame_index': index, 'color_preset_id': selected} for index in (0, 4, 8)]
            orb['model_version'] = 3
            orb['seed_policy'] = content['seed_policy']
            orb['seed_salt'] = 'preserved-original-salt'
            orb['construction'].update(rotation_radians=0.75, light_origin=[0.25, 0.5])
        orb = content['orb_presets'][0]
        first = orb['tuples'][0]['color_preset_id']
        color = deepcopy(content['colors'][first])
        color['name'] = 'Alternative palette'
        color['rgba'][0] = '#010203ff'
        color['color_preset_id'] = color_identity(color)
        second = color['color_preset_id']
        content['colors'][second] = color
        orb['tuples'].append({'frame_index': 3, 'color_preset_id': second})
        self.expected_colors = {first, second}
        self.original_orb = deepcopy(orb)
        self.identity = orb['orb_preset_id']
        self.original_bundle = encode(bundle)
        bundle_path.write_bytes(self.original_bundle)
        self.folder = self.root / 'orb_presets' / self.identity
        self.originals = {}
        for name in ('Earlier sun', 'Current sun'):
            individual = deepcopy(orb)
            individual['name'] = name
            manifest = {'format_version': 2, 'kind': 'orb_preset', 'name': name,
                        'content': {'model_version': 2, 'seed_policy': content['seed_policy'],
                                    'orb_presets': [individual], 'colors': deepcopy(content['colors'])}}
            data = encode(manifest)
            revision = digest(data)
            self.originals[revision] = data
            (self.folder / 'revisions').mkdir(parents=True, exist_ok=True)
            (self.folder / 'revisions' / (revision + '.json')).write_bytes(data)
        self.current_revision = revision
        (self.folder / 'preset.json').write_bytes(encode({'format_version': 2, 'kind': 'orb_preset',
            'id': self.identity, 'name': 'Current sun', 'current_revision': revision}))
        (self.folder / 'previews').mkdir()
        (self.folder / 'previews/kept.png').write_bytes(b'preserved original image')
        self.collection_folder = self.root / 'orb_collections' / ('1' * 32)
        (self.collection_folder / 'revisions').mkdir(parents=True)
        collection = deepcopy(content)
        collection['member_sizes'][self.identity] = ['small', 'medium']
        self.collection_original = encode({'format_version': 2, 'kind': 'orb_collection',
                                          'name': 'Custom collection', 'content': collection})
        self.collection_revision = digest(self.collection_original)
        (self.collection_folder / 'revisions' / (self.collection_revision + '.json')).write_bytes(self.collection_original)
        (self.collection_folder / 'preset.json').write_bytes(encode({'format_version': 2, 'kind': 'orb_collection',
            'id': '1' * 32, 'name': 'Custom collection', 'current_revision': self.collection_revision}))

    def files(self):
        return {str(path.relative_to(self.root)): path.read_bytes() for path in self.root.rglob('*') if path.is_file()}

    def test_split_palettes_preserve_recipes_collections_and_history(self):
        report = migrate(self.root)
        self.assertEqual(report['original_orbs'], 1)
        self.assertEqual(report['migrated_orbs'], 2)
        mapping = report['orb_revision_maps'][self.identity][self.current_revision]
        self.assertEqual(mapping[0]['id'], self.identity)
        self.assertEqual(len(mapping), 2)
        actual_colors = set()
        for selected in mapping:
            folder = self.root / 'orb_presets' / selected['id']
            header = json.loads((folder / 'preset.json').read_bytes())
            self.assertEqual(header['current_revision'], selected['revision'])
            data = (folder / 'revisions' / (selected['revision'] + '.json')).read_bytes()
            self.assertEqual(digest(data), selected['revision'])
            content = json.loads(data)['content']
            validate_collection(content, self.catalogue)
            orb = content['orb_presets'][0]
            self.assertEqual(orb['model_version'], 4)
            for field in ('tuples', 'seed_salt', 'seed_policy'):
                self.assertNotIn(field, orb)
            self.assertEqual(orb['body_roles'], self.original_orb['body_roles'])
            self.assertEqual(orb['scene_type'], self.original_orb['scene_type'])
            self.assertEqual(orb['construction'], {key: value for key, value in self.original_orb['construction'].items()
                                                 if key not in ('rotation_radians', 'light_origin')})
            self.assertEqual(orb['provenance'], self.original_orb['provenance'])
            actual_colors.add(orb['color_preset_id'])
            self.assertEqual(set(content['colors']), {orb['color_preset_id']})
        self.assertEqual(actual_colors, self.expected_colors)
        for revision, original in self.originals.items():
            self.assertEqual((self.folder / 'legacy_frame_revisions' / (revision + '.json')).read_bytes(), original)
            self.assertFalse((self.folder / 'revisions' / (revision + '.json')).exists())
        self.assertEqual((self.folder / 'previews/kept.png').read_bytes(), b'preserved original image')
        self.assertEqual((self.collection_folder / 'legacy_frame_revisions' / (self.collection_revision + '.json')).read_bytes(), self.collection_original)
        header = json.loads((self.collection_folder / 'preset.json').read_bytes())
        data = (self.collection_folder / 'revisions' / (header['current_revision'] + '.json')).read_bytes()
        self.assertEqual(digest(data), header['current_revision'])
        content = json.loads(data)['content']
        validate_collection(content, self.catalogue)
        for selected in mapping:
            self.assertEqual(content['member_sizes'][selected['id']], ['small', 'medium'])
        bundle = json.loads((self.root / 'orb_editor/defaults/orb_collection.json').read_bytes())
        validate_collection(bundle['content'], self.catalogue, allow_incomplete=False)
        self.assertEqual((self.root / 'backfolder/visual_preset_migration/orb_collection.json').read_bytes(), self.original_bundle)
        before = self.files()
        self.assertEqual(migrate(self.root), report)
        self.assertEqual(before, self.files())

    def test_corrupt_history_fails_before_mutating_libraries(self):
        revision = next(value for value in self.originals if value != self.current_revision)
        (self.folder / 'revisions' / (revision + '.json')).write_bytes(b'corrupt')
        before = self.files()
        with self.assertRaisesRegex(ValueError, 'Altered orb revision'):
            migrate(self.root)
        self.assertEqual(before, self.files())


if __name__ == '__main__':
    unittest.main()
