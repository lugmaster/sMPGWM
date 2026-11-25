"""Owned individual samples cannot cross semantic IDs or construction changes."""

from copy import deepcopy
import json
from pathlib import Path
import tempfile
import unittest

from preset_store import digest
from recipe_previews import attach_previews, copy_matching_previews, preview_asset, retain_job_previews
from recipe_renderer import resolve_recipe
from recipe_service import DEFAULT_COLLECTION_ID, RecipeService


class IndividualPreviewTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.root = Path(self.directory.name)
        config = json.loads((Path(__file__).parent / 'config.json').read_bytes())
        config['source_project'] = str(self.root / 'missing')
        config['godot_executable'] = str(self.root / 'missing.exe')
        self.service = RecipeService(self.root, config)
        self.collection = self.service.load_collection(DEFAULT_COLLECTION_ID)
        content = deepcopy(self.collection['content'])
        content['orb_presets'] = content['orb_presets'][:1]
        self.saved = self.service.save_orb('Reusable sun', content)

    def loaded(self, saved=None):
        return attach_previews(self.service.orbs, deepcopy(saved or self.saved), '/recipe-orb-assets')

    def test_owned_samples_survive_source_loss_and_keep_seed(self):
        before = self.service.collections.path(DEFAULT_COLLECTION_ID, 'previews/manifest.json').read_bytes()
        copy_matching_previews(self.service.collections, DEFAULT_COLLECTION_ID, self.service.orbs, self.saved)
        samples = self.loaded()['previews']
        self.assertEqual(len(samples), 3)
        self.assertEqual({sample['preview_world_seed'] for sample in samples}, {20261120})
        self.assertEqual({sample['frame_index'] for sample in samples}, {0, 3, 6})
        self.assertEqual(before, self.service.collections.path(DEFAULT_COLLECTION_ID, 'previews/manifest.json').read_bytes())
        sample = samples[0]
        owned = preview_asset(self.service.orbs, self.saved['id'], 'previews/' + sample['file'])
        self.assertEqual(digest(owned.read_bytes()), sample['sha256'])
        source = self.service.collections.path(DEFAULT_COLLECTION_ID, 'previews/' + sample['file'])
        source.rename(source.with_suffix('.unavailable'))
        self.assertEqual(len(self.loaded()['previews']), 3)
        with self.assertRaises(FileNotFoundError):
            preview_asset(self.service.orbs, self.saved['id'], 'previews/unknown.png')

    def test_save_as_and_changed_construction_hide_inherited_samples(self):
        copy_matching_previews(self.service.collections, DEFAULT_COLLECTION_ID, self.service.orbs, self.saved)
        copied = self.service.save_orb('Separate sun', self.saved['content'], self.saved['id'], True)
        copy_matching_previews(self.service.orbs, self.saved['id'], self.service.orbs, copied)
        self.assertEqual(self.loaded(copied)['previews'], [])
        changed = deepcopy(self.saved)
        changed['content']['orb_presets'][0]['construction']['dither'] = True
        self.assertEqual(self.loaded(changed)['previews'], [])
        sample = self.loaded()['previews'][0]
        self.service.orbs.path(self.saved['id'], 'previews/' + sample['file']).write_bytes(b'corrupt')
        self.assertEqual(self.loaded()['previews'], [])
        with self.assertRaises(ValueError):
            preview_asset(self.service.orbs, self.saved['id'], 'previews/' + sample['file'])

    def test_only_exact_completed_jobs_are_retained(self):
        orb = self.saved['content']['orb_presets'][0]
        color = self.saved['content']['colors'][orb['tuples'][0]['color_preset_id']]
        folder = self.root / 'workspace/orb_drafts' / ('a' * 32) / 'frame_01'
        folder.mkdir(parents=True)
        (folder / 'thumbnail.png').write_bytes(b'thumbnail')
        (folder / 'source.png').write_bytes(b'source')
        job = {'id': 'a' * 32, 'status': 'complete', 'orb_preset_id': orb['orb_preset_id'],
               'color_preset_id': color['color_preset_id'], 'preview_world_seed': 123,
               'recipe': resolve_recipe(orb, color, 123), 'provenance': orb['provenance'],
               'rendering_method': 'gl_compatibility', 'rendering_driver': 'opengl3',
               'files': {'frame_01/thumbnail.png': digest(b'thumbnail'), 'frame_01/source.png': digest(b'source')}}
        stale = deepcopy(job)
        stale['recipe']['seed'] += 1
        retain_job_previews(self.root, self.service.orbs, self.saved, [stale])
        self.assertEqual(self.loaded()['previews'], [])
        retain_job_previews(self.root, self.service.orbs, self.saved, [job])
        samples = self.loaded()['previews']
        self.assertEqual(len(samples), 1)
        self.assertEqual(samples[0]['preview_world_seed'], 123)
        self.assertEqual(samples[0]['source_sha256'], digest(b'source'))


if __name__ == '__main__':
    unittest.main()
