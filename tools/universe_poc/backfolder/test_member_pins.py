"""Portable member pins and explicit historical extraction publication boundaries."""

from copy import deepcopy
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from orb_model import orb_revision, validate_collection
from recipe_service import DEFAULT_COLLECTION_ID, RecipeService


class MemberPinTests(unittest.TestCase):
    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.addCleanup(self.folder.cleanup)
        config = json.loads(Path(__file__).with_name('config.json').read_bytes())
        config['source_project'] = self.folder.name + '/absent'
        config['godot_executable'] = self.folder.name + '/absent.exe'
        self.service = RecipeService(self.folder.name, config)
        self.source = self.service.load_collection(DEFAULT_COLLECTION_ID)
        self.content = deepcopy(self.source['content'])
        self.content['orb_presets'] = self.content['orb_presets'][:1]
        self.empty = {'model_version': 2, 'seed_policy': self.content['seed_policy'],
                      'orb_presets': [], 'colors': {}}

    def test_explicit_pins_are_portable_and_do_not_follow_updates(self):
        orb = self.service.save_orb('Reusable', self.content)
        content = self.service.add_collection_member(self.empty, orb['id'], orb['revision'])
        first = self.service.save_collection('First', content)
        second = self.service.save_collection('Second', content)
        self.assertEqual(first['content']['model_version'], 3)
        self.assertEqual(first['content']['member_pins'][0]['revision'], orb['revision'])
        changed = deepcopy(orb['content'])
        changed['orb_presets'][0]['tuples'] = changed['orb_presets'][0]['tuples'][:1]
        newer = self.service.save_orb('Updated', changed, orb['id'])
        self.assertNotEqual(newer['revision'], orb['revision'])
        for collection in (first, second):
            self.assertEqual(self.service.load_collection(collection['id'])['content'], content)
        with patch.object(self.service.orbs, 'load', side_effect=AssertionError('Live library lookup')):
            self.assertEqual(self.service.load_collection(first['id'])['content'], content)
        with self.assertRaisesRegex(ValueError, 'explicitly replace'):
            self.service.add_collection_member(content, orb['id'], newer['revision'])
        updated = self.service.add_collection_member(content, orb['id'], newer['revision'], replace=True)
        self.assertEqual(updated['member_pins'][0]['revision'], newer['revision'])
        self.assertEqual(len(updated['orb_presets']), 1)

    def test_mutation_of_snapshot_or_pin_fails_before_publication(self):
        orb = self.service.save_orb('Reusable', self.content)
        content = self.service.add_collection_member(self.empty, orb['id'], orb['revision'])
        saved = self.service.save_collection('Pinned', content)
        path = self.service.collections.path(saved['id'], 'preset.json')
        before = path.read_bytes()
        revisions = list(path.parent.joinpath('revisions').iterdir())
        for mutation in ('tuples', 'name', 'pin', 'duplicate'):
            changed = deepcopy(content)
            if mutation == 'tuples':
                changed['orb_presets'][0]['tuples'] = []
            elif mutation == 'name':
                changed['orb_presets'][0]['name'] = 'Unsaved draft'
            elif mutation == 'pin':
                changed['member_pins'][0]['revision'] = 'f' * 64
            else:
                changed['member_pins'].append(deepcopy(changed['member_pins'][0]))
            with self.assertRaises(ValueError):
                self.service.save_collection('Pinned', changed, saved['id'])
            self.assertEqual(path.read_bytes(), before)
            self.assertEqual(list(path.parent.joinpath('revisions').iterdir()), revisions)

    def test_extract_conflicting_history_keeps_current_pointer_until_selected(self):
        identity = self.content['orb_presets'][0]['orb_preset_id']
        first = self.service.extract_orb(self.source['id'], self.source['revision'], identity)
        source_file = self.service.collections.path(self.source['id'], f'revisions/{self.source["revision"]}.json')
        source_bytes = source_file.read_bytes()
        again = self.service.extract_orb(self.source['id'], self.source['revision'], identity)
        self.assertEqual(first['revision'], again['revision'])
        changed = deepcopy(self.content)
        changed['orb_presets'][0]['construction']['dither'] = not changed['orb_presets'][0]['construction']['dither']
        history = self.service.save_collection('Different construction', changed)
        header_path = self.service.orbs.path(identity, 'preset.json')
        header = header_path.read_bytes()
        conflict = self.service.extract_orb(history['id'], history['revision'], identity)
        self.assertTrue(conflict['requires_selection'])
        self.assertFalse(conflict['current_changed'])
        self.assertEqual(header_path.read_bytes(), header)
        self.assertEqual(self.service.load_orb(identity, conflict['revision'])['revision'], conflict['revision'])
        selected = self.service.extract_orb(history['id'], history['revision'], identity, select_revision=True)
        self.assertTrue(selected['current_changed'])
        self.assertEqual(self.service.load_orb(identity)['revision'], conflict['revision'])
        self.assertEqual(source_file.read_bytes(), source_bytes)

    def test_historical_empty_member_is_recovery_only(self):
        content = deepcopy(self.content)
        orb = content['orb_presets'][0]
        orb['tuples'] = []
        orb['revision'] = orb_revision(orb)
        identity = 'a' * 32
        revision = self.service.collections.save(identity, 'Historical draft', content)
        path = self.service.collections.path(identity, f'revisions/{revision}.json')
        before = path.read_bytes()
        recovered = self.service.extract_orb(identity, revision, orb['orb_preset_id'])
        self.assertTrue(recovered['draft'])
        self.assertTrue(recovered['colors'])
        self.assertTrue(all(color['scene_type'] == orb['scene_type'] for color in recovered['colors'].values()))
        self.assertFalse(self.service.orbs.path(orb['orb_preset_id'], 'preset.json').exists())
        self.assertEqual(path.read_bytes(), before)
        with self.assertRaisesRegex(ValueError, 'at least one tuple'):
            self.service.save_collection('Rejected', content)
        valid = self.service.save_orb('Recovered replacement', self.content)
        replacement = self.service.add_collection_member(self.empty, valid['id'], valid['revision'])
        self.service.validate_collection_submission(replacement, identity, revision)

    def test_pin_reconstruction_and_tampered_color_rejected(self):
        orb = self.service.save_orb('Reusable', self.content)
        content = self.service.add_collection_member(self.empty, orb['id'], orb['revision'])
        validate_collection(content, self.service.catalogue)
        snapshot = content['member_pins'][0]['manifest']['content']['orb_presets'][0]
        self.assertEqual(snapshot['revision'], orb_revision(snapshot))
        self.assertNotEqual(snapshot['revision'], content['member_pins'][0]['revision'])
        content['member_pins'][0]['manifest']['content']['colors'].clear()
        with self.assertRaises(ValueError):
            validate_collection(content, self.service.catalogue)

    def test_submission_rejects_unsaved_version_two_drafts(self):
        self.service.validate_collection_submission(self.empty)
        with self.assertRaisesRegex(ValueError, 'Save individual orbs'):
            self.service.validate_collection_submission(self.content)
        self.service.validate_collection_submission(self.source['content'], self.source['id'], self.source['revision'])
        changed = deepcopy(self.source['content'])
        changed['orb_presets'][0]['name'] = 'Unsaved change'
        with self.assertRaisesRegex(ValueError, 'Save individual orbs'):
            self.service.validate_collection_submission(changed, self.source['id'], self.source['revision'])
        self.service.validate_collection_submission(self.source['content'], self.source['id'])
        self.service.validate_collection_submission(self.content, self.source['id'], self.source['revision'])
        with self.assertRaisesRegex(ValueError, 'exact source'):
            self.service.validate_collection_submission(self.source['content'], source_revision=self.source['revision'])

    def test_malformed_content_and_names_fail_before_files(self):
        for malformed in (None, [], 'invalid', 4):
            with self.assertRaises(ValueError):
                self.service.validate_collection_submission(malformed)
            with self.assertRaises(ValueError):
                self.service.save_orb('Invalid', malformed)
        identity = 'e' * 32
        for name in ('', '   ', 'x' * 121, None, []):
            with self.assertRaises(ValueError):
                self.service.save_collection(name, self.empty, identity)
            self.assertFalse((self.service.collections.root / identity).exists())

    def test_submission_rejects_valid_but_unpublished_envelopes(self):
        forged = self.service.pin_collection(self.content)
        with self.assertRaisesRegex(ValueError, 'existing saved individual'):
            self.service.validate_collection_submission(forged)
        orb = self.service.save_orb('Reusable', self.content)
        content = self.service.add_collection_member(self.empty, orb['id'], orb['revision'])
        self.service.validate_collection_submission(content)
        forged = deepcopy(content)
        forged['orb_presets'][0]['name'] = 'Unsaved draft'
        forged['orb_presets'][0]['revision'] = orb_revision(forged['orb_presets'][0])
        legacy = {key: value for key, value in forged.items() if key != 'member_pins'}
        legacy['model_version'] = 2
        forged = self.service.pin_collection(legacy)
        with self.assertRaisesRegex(ValueError, 'existing saved individual'):
            self.service.validate_collection_submission(forged)

    def test_submission_preserves_owned_source_pins_without_library(self):
        saved = self.service.save_collection('Portable', self.content)
        self.service.validate_collection_submission(saved['content'], saved['id'], saved['revision'])
        converted_default = self.service.pin_collection(self.source['content'])
        self.service.validate_collection_submission(converted_default, self.source['id'], self.source['revision'])
        removed = deepcopy(saved['content'])
        removed['orb_presets'].clear()
        removed['member_pins'].clear()
        self.service.validate_collection_submission(removed, saved['id'], saved['revision'])


if __name__ == '__main__':
    unittest.main()
