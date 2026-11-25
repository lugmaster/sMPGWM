from copy import deepcopy
import json
from pathlib import Path
import shutil
import tempfile
import unittest
from unittest.mock import patch

import migrate_collection_sizes
from migrate_collection_sizes import migrate
from orb_editor.orb_model import coverage, validate_collection
from orb_editor.preset_store import digest, encode


class CollectionSizeMigrationTests(unittest.TestCase):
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
        sizes = content.pop('member_sizes', {})
        content.pop('member_pins', None)
        content['model_version'] = 2
        for orb in content['orb_presets']:
            orb['model_version'] = 2
            orb['size_types'] = sizes.get(orb['orb_preset_id'], orb.get('size_types', []))
        bundle_path.write_bytes(encode(bundle))
        self.orb = deepcopy(content['orb_presets'][0])
        self.identity = self.orb['orb_preset_id']
        self.folder = self.root / 'orb_presets' / self.identity
        (self.folder / 'revisions').mkdir(parents=True)
        self.originals = {}
        for name in ('Previous sun', 'Current sun'):
            orb = deepcopy(self.orb)
            orb['name'] = name
            manifest = {'format_version': 2, 'kind': 'orb_preset', 'name': name,
                        'content': {'model_version': 2, 'seed_policy': content['seed_policy'],
                                    'orb_presets': [orb], 'colors': content['colors']}}
            data = encode(manifest)
            revision = digest(data)
            self.originals[revision] = data
            (self.folder / 'revisions' / (revision + '.json')).write_bytes(data)
        (self.folder / 'preset.json').write_bytes(encode({'format_version': 2, 'kind': 'orb_preset',
            'id': self.identity, 'name': 'Current sun', 'current_revision': revision}))
        (self.folder / 'previews').mkdir()
        (self.folder / 'previews/kept.png').write_bytes(b'unchanged preview')
        old = self.root / 'orb_collections' / ('1' * 32)
        old.mkdir(parents=True)
        (old / 'preset.json').write_bytes(b'old collection header')
        (old / 'asset.png').write_bytes(b'collection asset')

    def test_migrates_every_revision_preserves_assets_and_is_idempotent(self):
        report = migrate(self.root)
        self.assertEqual(report['orb_presets'], 1)
        self.assertEqual(report['orb_revisions'], 2)
        self.assertEqual(report['archived_collections'], 1)
        for old, original in self.originals.items():
            new = report['orb_revision_maps'][self.identity][old]
            self.assertEqual((self.folder / 'legacy_revisions' / (old + '.json')).read_bytes(), original)
            self.assertFalse((self.folder / 'revisions' / (old + '.json')).exists())
            data = (self.folder / 'revisions' / (new + '.json')).read_bytes()
            self.assertEqual(digest(data), new)
            content = json.loads(data)['content']
            validate_collection(content, self.catalogue)
            orb = content['orb_presets'][0]
            self.assertEqual(orb['model_version'], 3)
            self.assertNotIn('size_types', orb)
            for field in ('orb_preset_id', 'construction', 'tuples', 'provenance', 'seed_salt', 'body_roles'):
                self.assertEqual(orb[field], self.orb[field])
        self.assertEqual((self.folder / 'previews/kept.png').read_bytes(), b'unchanged preview')
        archived = self.root / report['collection_backup'] / ('1' * 32)
        self.assertEqual((archived / 'preset.json').read_bytes(), b'old collection header')
        self.assertEqual((archived / 'asset.png').read_bytes(), b'collection asset')
        headers = list((self.root / 'orb_collections').glob('*/preset.json'))
        self.assertEqual(len(headers), 1)
        header = json.loads(headers[0].read_bytes())
        content = json.loads((headers[0].parent / 'revisions' / (header['current_revision'] + '.json')).read_bytes())['content']
        self.assertTrue(coverage(content, self.catalogue)['ready'])
        validate_collection(content, self.catalogue, allow_incomplete=False)
        before = {str(path.relative_to(self.root)): path.read_bytes() for path in self.root.rglob('*') if path.is_file()}
        self.assertEqual(migrate(self.root), report)
        after = {str(path.relative_to(self.root)): path.read_bytes() for path in self.root.rglob('*') if path.is_file()}
        self.assertEqual(before, after)

    def test_invalid_revision_fails_before_mutating_any_library(self):
        path = next((self.folder / 'revisions').glob('*.json'))
        path.write_bytes(b'corrupt revision')
        before = {str(path.relative_to(self.root)): path.read_bytes() for path in self.root.rglob('*') if path.is_file()}
        with self.assertRaisesRegex(ValueError, 'Altered orb revision'):
            migrate(self.root)
        after = {str(path.relative_to(self.root)): path.read_bytes() for path in self.root.rglob('*') if path.is_file()}
        self.assertEqual(before, after)

    def test_interrupted_header_switch_can_be_retried(self):
        original_write = migrate_collection_sizes.write
        header_path = self.folder / 'preset.json'
        header = json.loads(header_path.read_bytes())

        def interrupted_write(path, data):
            if path == header_path:
                raise OSError('Interrupted header switch')
            original_write(path, data)

        with patch.object(migrate_collection_sizes, 'write', side_effect=interrupted_write):
            with self.assertRaisesRegex(OSError, 'Interrupted header switch'):
                migrate(self.root)
        self.assertEqual(json.loads(header_path.read_bytes()), header)
        self.assertTrue((self.folder / 'revisions' / (header['current_revision'] + '.json')).is_file())
        report = migrate(self.root)
        current = json.loads(header_path.read_bytes())['current_revision']
        content = json.loads((self.folder / 'revisions' / (current + '.json')).read_bytes())['content']
        validate_collection(content, self.catalogue)
        for revision, original in self.originals.items():
            self.assertEqual((self.folder / 'legacy_revisions' / (revision + '.json')).read_bytes(), original)
            self.assertFalse((self.folder / 'revisions' / (revision + '.json')).exists())
        self.assertEqual(len(list((self.root / 'orb_collections').glob('*/preset.json'))), 1)
        self.assertEqual(migrate(self.root), report)


if __name__ == '__main__':
    unittest.main()
