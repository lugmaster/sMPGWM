import copy
import json
from pathlib import Path
import tempfile
import unittest

from generate import DEFAULTS, generate
from orb_editor.application import EditorApplication
from orb_editor.preset_store import digest, encode


class OrbEditorTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.root = Path(self.temporary.name)
        settings = {'source_project': str(self.root / 'missing-source'),
                    'godot_executable': str(self.root / 'missing-engine'),
                    'rendering_method': 'gl_compatibility', 'rendering_driver': 'opengl3', 'timeout_seconds': 30}
        (self.root / 'rendering.json').write_bytes(encode(settings))
        self.app = EditorApplication(self.root)
        self.default_id = self.app.recipes.bootstrap()['default_collection_id']
        self.original = self.post('collection/load', {'id': self.default_id})
        orb = self.original['content']['orb_presets'][1]
        self.orb_content = {'model_version': 2, 'seed_policy': self.original['content']['seed_policy'],
                            'orb_presets': [copy.deepcopy(orb)],
                            'colors': copy.deepcopy(self.original['content']['colors'])}

    def tearDown(self):
        self.app.close()
        self.temporary.cleanup()

    def post(self, action, payload):
        status, data, mime = self.app.handle_post('/api/recipes/' + action, payload)
        self.assertEqual(status, 200)
        return json.loads(data)

    def test_saved_collection_is_current_generator_input(self):
        original_header = (self.root / 'orb_collections' / self.default_id / 'preset.json').read_bytes()
        saved = self.post('collection/save', {'id': self.default_id, 'revision': self.original['revision'],
                         'name': 'Reviewed collection', 'content': self.original['content'], 'save_as': True})
        self.assertNotEqual(saved['id'], self.default_id)
        folder = self.root / 'orb_collections' / saved['id']
        header = json.loads((folder / 'preset.json').read_bytes())
        data = (folder / 'revisions' / (header['current_revision'] + '.json')).read_bytes()
        self.assertEqual(digest(data), saved['revision'])
        content = json.loads(data)['content']
        world = generate(content, copy.deepcopy(DEFAULTS), 42)
        self.assertTrue(world['bodies'])
        self.assertEqual(world['collection'], saved['content'])
        self.assertEqual((self.root / 'orb_collections' / self.default_id / 'preset.json').read_bytes(), original_header)
        self.assertFalse((self.root / 'universe_presets').exists())

    def test_orb_revision_pins_update_only_when_explicit(self):
        saved = self.post('orb/save', {'name': 'Shared planet', 'content': self.orb_content, 'save_as': True})
        empty = {'model_version': 2, 'seed_policy': self.original['content']['seed_policy'], 'orb_presets': [], 'colors': {}}
        content = self.post('collection/member', {'content': empty, 'orb_id': saved['id'], 'revision': saved['revision']})
        published = self.post('collection/save', {'name': 'Pinned planets', 'content': content})
        revised_content = copy.deepcopy(saved['content'])
        revised_content['orb_presets'][0]['construction']['rotation_radians'] = 0.75
        revised = self.post('orb/save', {'id': saved['id'], 'name': 'Shared planet', 'content': revised_content})
        self.assertNotEqual(saved['revision'], revised['revision'])
        previous = self.post('collection/load', {'id': published['id']})
        self.assertEqual(previous['content']['member_pins'][0]['revision'], saved['revision'])
        updated = self.post('collection/member', {'content': previous['content'], 'orb_id': revised['id'],
                            'revision': revised['revision'], 'replace': True})
        latest = self.post('collection/save', {'id': published['id'], 'revision': published['revision'],
                           'name': published['name'], 'content': updated})
        self.assertEqual(latest['content']['member_pins'][0]['revision'], revised['revision'])
        historical = self.post('collection/load', {'id': published['id'], 'revision': published['revision']})
        self.assertEqual(historical['content'], previous['content'])

    def test_unsaved_member_mutation_is_rejected(self):
        saved = self.post('orb/save', {'name': 'Member', 'content': self.orb_content, 'save_as': True})
        empty = {'model_version': 2, 'seed_policy': self.original['content']['seed_policy'], 'orb_presets': [], 'colors': {}}
        content = self.post('collection/member', {'content': empty, 'orb_id': saved['id'], 'revision': saved['revision']})
        content['orb_presets'][0]['construction']['rotation_radians'] = 9
        with self.assertRaises(ValueError):
            self.post('collection/save', {'name': 'Invalid member', 'content': content})

    def test_collection_sizes_are_independent_of_shared_orb_revision(self):
        saved = self.post('orb/save', {'name': 'Shared planet', 'content': self.orb_content, 'save_as': True})
        identity = saved['id']
        self.assertNotIn('size_types', saved['content']['orb_presets'][0])
        empty = {'model_version': 4, 'seed_policy': self.original['content']['seed_policy'],
                 'orb_presets': [], 'colors': {}, 'member_sizes': {}, 'member_pins': []}
        member = self.post('collection/member', {'content': empty, 'orb_id': identity, 'revision': saved['revision']})
        small = copy.deepcopy(member)
        small['member_sizes'][identity] = ['small']
        first = self.post('collection/save', {'name': 'Small planets', 'content': small})
        large = copy.deepcopy(member)
        large['member_sizes'][identity] = ['large', 'ultra_large']
        second = self.post('collection/save', {'name': 'Large planets', 'content': large})
        for collection, sizes in ((first, ['small']), (second, ['large', 'ultra_large'])):
            loaded = self.post('collection/load', {'id': collection['id'], 'revision': collection['revision']})
            self.assertEqual(loaded['content']['member_sizes'][identity], sizes)
            self.assertEqual(loaded['content']['member_pins'][0]['revision'], saved['revision'])
        self.assertEqual(self.post('orb/load', {'id': identity})['revision'], saved['revision'])
        self.assertTrue(first['readiness']['coverage']['planets']['small'])
        self.assertFalse(first['readiness']['coverage']['planets']['large'])

        updated_content = copy.deepcopy(saved['content'])
        updated_content['orb_presets'][0]['construction']['rotation_radians'] = 0.75
        revised = self.post('orb/save', {'id': identity, 'name': saved['name'], 'content': updated_content})
        updated = self.post('collection/member', {'content': first['content'], 'orb_id': identity,
                            'revision': revised['revision'], 'replace': True})
        self.assertEqual(updated['member_sizes'][identity], ['small'])
        self.assertEqual(updated['member_pins'][0]['revision'], revised['revision'])

    def test_collection_size_edits_preserve_pins_and_allow_disabled_members(self):
        content = copy.deepcopy(self.original['content'])
        identity = content['orb_presets'][1]['orb_preset_id']
        content['member_sizes'][identity] = []
        saved = self.post('collection/save', {'id': self.default_id, 'revision': self.original['revision'],
                          'name': 'Disabled planets', 'content': content, 'save_as': True})
        self.assertEqual(saved['content']['member_sizes'][identity], [])
        self.assertEqual(saved['content']['member_pins'], self.original['content']['member_pins'])
        self.assertFalse(saved['readiness']['coverage']['planets']['small'])
        self.assertEqual(self.post('collection/load', {'id': self.default_id})['content'], self.original['content'])

    def test_invalid_collection_sizes_and_orb_size_settings_are_rejected(self):
        for sizes in (['unknown'], ['small', 'small'], 'small', None):
            content = copy.deepcopy(self.original['content'])
            identity = content['orb_presets'][0]['orb_preset_id']
            content['member_sizes'][identity] = sizes
            with self.subTest(sizes=sizes), self.assertRaises(ValueError):
                self.post('collection/save', {'id': self.default_id, 'revision': self.original['revision'],
                          'name': 'Invalid sizes', 'content': content, 'save_as': True})
        content = copy.deepcopy(self.orb_content)
        content['orb_presets'][0]['size_types'] = ['small']
        with self.assertRaises(ValueError):
            self.post('orb/save', {'name': 'Invalid orb size setting', 'content': content, 'save_as': True})

    def test_archived_generation_routes_are_not_restored(self):
        for action in ('generate', 'universe/load', 'universe/save'):
            with self.subTest(action=action), self.assertRaises(FileNotFoundError):
                self.post(action, {})
        with self.assertRaises(FileNotFoundError):
            self.app.handle_get('/../rendering.json')

    def test_browser_number_roundtrip_preserves_collection_pins(self):
        def browser_numbers(content):
            return json.loads(json.dumps(content), parse_float=lambda value:
                int(float(value)) if float(value).is_integer() else float(value))

        content = browser_numbers(self.original['content'])
        identity = content['orb_presets'][0]['orb_preset_id']
        self.assertNotEqual(encode(content), encode(self.original['content']))
        content['member_sizes'][identity] = ['small']
        saved = self.post('collection/save', {'id': self.default_id, 'revision': self.original['revision'],
                          'name': 'Browser collection', 'content': content, 'save_as': True})
        self.assertEqual(encode(saved['content']['member_pins']), encode(self.original['content']['member_pins']))
        self.assertEqual(saved['content']['member_sizes'][identity], ['small'])

        orb = self.post('orb/save', {'name': 'Additional member', 'content': self.orb_content, 'save_as': True})
        added = self.post('collection/member', {'content': browser_numbers(saved['content']),
                         'collection_id': saved['id'], 'collection_revision': saved['revision'],
                         'orb_id': orb['id'], 'revision': orb['revision']})
        self.assertEqual(encode(added['member_pins'][:-1]), encode(saved['content']['member_pins']))
        self.assertEqual(added['member_sizes'][identity], ['small'])

        empty = {'model_version': 4, 'seed_policy': content['seed_policy'], 'orb_presets': [],
                 'colors': {}, 'member_pins': [], 'member_sizes': {}}
        member = self.post('collection/member', {'content': empty, 'orb_id': orb['id'], 'revision': orb['revision']})
        independent = self.post('collection/save', {'name': 'Browser draft', 'content': browser_numbers(member)})
        self.assertEqual(encode(independent['content']['member_pins']), encode(member['member_pins']))

        changed = browser_numbers(saved['content'])
        changed['orb_presets'][0]['construction']['rotation_radians'] = 1.25
        changed['member_pins'][0]['manifest']['content']['orb_presets'][0]['construction']['rotation_radians'] = 1.25
        with self.assertRaises(ValueError):
            self.post('collection/save', {'id': saved['id'], 'revision': saved['revision'],
                      'name': saved['name'], 'content': changed})


if __name__ == '__main__':
    unittest.main()
