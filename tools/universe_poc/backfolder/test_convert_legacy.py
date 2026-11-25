"""Explicit conversion must retain old data and avoid widening eligibility."""

from copy import deepcopy
from contextlib import redirect_stdout
import io
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from convert_legacy import main, propose, publish
from orb_model import orb_revision
from preset_store import PresetStore
from recipe_service import RecipeService, DEFAULT_COLLECTION_ID


class LegacyConversionTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.root = Path(self.directory.name)
        self.config = json.loads((Path(__file__).parent / 'config.json').read_bytes())
        self.config['source_project'] = str(self.root / 'missing')
        self.config['godot_executable'] = str(self.root / 'missing.exe')
        self.service = RecipeService(self.root, self.config)
        content = self.service.load_collection(DEFAULT_COLLECTION_ID)['content']
        orb = content['orb_presets'][1]
        color = content['colors'][orb['tuples'][0]['color_preset_id']]
        self.recipe = {**deepcopy(orb['construction']), **deepcopy(orb['provenance']),
                       'colors': deepcopy(color['rgba']), 'palette_label': 'Legacy sand', 'seed': 99,
                       'frame_number': 1}

    def entry(self, identity, role='planets', size='large', frame=1, seed=99):
        return {'asset_id': identity, 'type': 'terran_dry', 'role': role, 'size_category': size,
                'recipe': {**deepcopy(self.recipe), 'frame_number': frame, 'seed': seed}}

    def proposal(self, entries):
        return propose({'entries': entries, 'settings': self.config}, self.service.catalogue)

    def reviewed(self, proposal):
        proposal['acknowledge_new_world_surfaces'] = True
        proposal['collection_name'] = 'Imported collection'
        proposal['universe_name'] = 'Imported universe'
        for index, orb in enumerate(proposal['collection']['orb_presets']):
            orb['name'] = f'Desert {index}'
            orb['seed_salt'] = f'reviewed-salt-{index}'
        return proposal

    def test_roles_and_sizes_do_not_expand_cartesian_product(self):
        proposal = self.proposal([self.entry('a', 'planets', 'large'), self.entry('b', 'moons', 'small')])
        cells = set()
        for orb in proposal['collection']['orb_presets']:
            for role in orb['body_roles']:
                for size in orb['size_types']:
                    cells.add((role, size))
        self.assertEqual(cells, {('planets', 'large'), ('moons', 'small')})
        saved = publish(self.service, self.reviewed(proposal))['collection']
        self.assertFalse(saved['readiness']['ready'])
        self.assertIn('planets/small', saved['readiness']['missing'])
        self.assertIn('moons/large', saved['readiness']['missing'])

    def test_duplicate_palettes_and_frames_are_deduplicated(self):
        first = self.entry('a', frame=1)
        alias = self.entry('b', frame=1)
        alias['recipe']['palette_label'] = 'Alias of same exact RGBA'
        last = self.entry('c', frame=9)
        proposal = self.proposal([first, alias, last])
        self.assertEqual(len(proposal['collection']['colors']), 1)
        self.assertEqual(len(proposal['collection']['orb_presets']), 1)
        tuples = proposal['collection']['orb_presets'][0]['tuples']
        self.assertEqual([item['frame_index'] for item in tuples], [0, 8])

    def test_different_old_seeds_require_separate_reviewed_groups(self):
        proposal = self.proposal([self.entry('a', seed=3), self.entry('b', seed=4)])
        groups = proposal['collection']['orb_presets']
        self.assertEqual(len(groups), 2)
        self.assertEqual({orb['legacy_seed_for_review'] for orb in groups}, {3, 4})
        self.assertTrue(all(orb['seed_salt'] == '' for orb in groups))

    def test_acknowledgment_names_and_salts_required_before_publication(self):
        baseline = (len(self.service.collections.list_entries()), len(self.service.universes.list_entries()))
        for missing in ('acknowledge_new_world_surfaces', 'collection_name', 'universe_name', 'name', 'seed_salt'):
            proposal = self.reviewed(self.proposal([self.entry('a')]))
            if missing == 'acknowledge_new_world_surfaces':
                proposal[missing] = False
            elif missing in ('name', 'seed_salt'):
                proposal['collection']['orb_presets'][0][missing] = ''
            else:
                proposal[missing] = ''
            with self.subTest(missing=missing), self.assertRaises(ValueError):
                publish(self.service, proposal)
            self.assertEqual((len(self.service.collections.list_entries()), len(self.service.universes.list_entries())), baseline)

    def test_publish_preserves_original_directory_bytes(self):
        store = PresetStore(self.root / 'presets')
        identity = 'a' * 32
        source = store.write(identity, 'sources/original.png', b'legacy original remains owned by old preset')
        revision = store.save(identity, 'Legacy', self.config, [self.entry('a')], [source])
        before = {path.relative_to(store.root).as_posix(): path.read_bytes()
                  for path in store.root.rglob('*') if path.is_file()}
        manifest = store.load(identity, revision)
        manifest_before = deepcopy(manifest)
        proposal = propose(manifest, self.service.catalogue)
        proposal_before = deepcopy(self.reviewed(proposal))
        result = publish(self.service, proposal)
        after = {path.relative_to(store.root).as_posix(): path.read_bytes()
                 for path in store.root.rglob('*') if path.is_file()}
        self.assertEqual(before, after)
        self.assertEqual(manifest, manifest_before)
        self.assertEqual(proposal, proposal_before)
        self.assertEqual(result['collection']['content']['orb_presets'][0]['seed_salt'], 'reviewed-salt-0')
        self.assertNotIn('legacy_seed_for_review', result['collection']['content']['orb_presets'][0])
        self.assertNotIn('godot_executable', result['universe']['content'])

    def run_cli(self, *arguments):
        (self.root / 'config.json').write_text(json.dumps(self.config), encoding='utf-8')
        output = io.StringIO()
        with patch('sys.argv', ['convert_legacy.py', '--root', str(self.root), *arguments]), redirect_stdout(output):
            main()
        return output.getvalue()

    def test_explicit_extraction_cli_preserves_source_and_samples(self):
        source = self.service.load_collection(DEFAULT_COLLECTION_ID)
        orb = source['content']['orb_presets'][0]
        before = {path.relative_to(self.service.collections.root).as_posix(): path.read_bytes()
                  for path in self.service.collections.root.rglob('*') if path.is_file()}
        arguments = ['--extract-collection', source['id'], '--revision', source['revision'],
                     '--orb', orb['orb_preset_id']]
        result = json.loads(self.run_cli(*arguments))
        imported = self.service.load_orb(result['id'], result['revision'])
        self.assertEqual(imported['content']['orb_presets'][0], orb)
        self.assertEqual(len(imported['previews']), 3)
        self.assertTrue(result['current_changed'])
        second = json.loads(self.run_cli(*arguments))
        self.assertEqual(second['revision'], result['revision'])
        self.assertFalse(second['current_changed'])
        after = {path.relative_to(self.service.collections.root).as_posix(): path.read_bytes()
                 for path in self.service.collections.root.rglob('*') if path.is_file()}
        self.assertEqual(before, after)

    def test_empty_history_cli_recovers_only_an_unpublished_draft(self):
        content = deepcopy(self.service.load_collection(DEFAULT_COLLECTION_ID)['content'])
        content['orb_presets'] = content['orb_presets'][:1]
        orb = content['orb_presets'][0]
        orb['tuples'] = []
        orb['revision'] = orb_revision(orb)
        identity = 'b' * 32
        revision = self.service.collections.save(identity, 'Historical incomplete', content)
        review = self.root / 'recovered.json'
        result = self.run_cli('--extract-collection', identity, '--revision', revision,
                              '--orb', orb['orb_preset_id'], '--review', str(review))
        self.assertIn('unpublished draft', result)
        recovered = json.loads(review.read_bytes())
        self.assertTrue(recovered['draft'])
        self.assertEqual(recovered['orb'], orb)
        self.assertEqual(self.service.orbs.list_entries(), [])


if __name__ == '__main__':
    unittest.main()
