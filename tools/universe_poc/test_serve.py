import copy
import hashlib
from http.client import HTTPConnection
from http.server import ThreadingHTTPServer
import json
from pathlib import Path
import tempfile
import threading
import unittest
from unittest.mock import patch

from generate import DEFAULTS, encode
import serve


class GeneratorServerTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.identity = '1' * 32
        self.folder = self.root / 'orb_collections' / self.identity
        (self.folder / 'revisions').mkdir(parents=True)
        bundled = Path(__file__).parent / 'orb_editor' / 'defaults' / 'orb_collection.json'
        self.original = json.loads(bundled.read_bytes())['content']
        self.old_revision = self.save_revision(self.original)
        self.updated = copy.deepcopy(self.original)
        self.updated['orb_presets'][0]['name'] = 'Updated sun'
        self.current_revision = self.save_revision(self.updated)
        self.set_current(self.old_revision)
        self.root_patch = patch.object(serve, 'ROOT', self.root)
        self.root_patch.start()
        self.addCleanup(self.root_patch.stop)
        self.texture_patch = patch.object(serve, 'prepare_textures')
        self.render = self.texture_patch.start()
        self.addCleanup(self.texture_patch.stop)
        self.server = ThreadingHTTPServer(('127.0.0.1', 0), serve.Handler)
        self.thread = threading.Thread(target=self.server.serve_forever, kwargs={'poll_interval': 0.01})
        self.thread.start()
        self.addCleanup(self.close_server)

    def close_server(self):
        self.server.shutdown()
        self.thread.join()
        self.server.server_close()

    def save_revision(self, content):
        data = encode({'format_version': 2, 'kind': 'orb_collection', 'name': 'Test collection',
                       'content': content})
        revision = hashlib.sha256(data).hexdigest()
        (self.folder / 'revisions' / (revision + '.json')).write_bytes(data)
        return revision

    def set_current(self, revision):
        (self.folder / 'preset.json').write_bytes(encode({'format_version': 2, 'kind': 'orb_collection',
            'id': self.identity, 'name': 'Test collection', 'current_revision': revision}))

    def request(self, method, path, payload=None, headers=None):
        connection = HTTPConnection('127.0.0.1', self.server.server_port, timeout=5)
        try:
            connection.request(method, path, body=None if payload is None else encode(payload),
                               headers=headers or {'Content-Type': 'application/json', 'X-Universe-Request': '1'})
            response = connection.getresponse()
            return response.status, json.loads(response.read())
        finally:
            connection.close()

    def generation_request(self):
        settings = copy.deepcopy(DEFAULTS)
        settings['systems'] = {size: [0, 0] for size in settings['systems']}
        settings['systems']['small'] = [1, 1]
        return {'collection': self.identity, 'settings': settings, 'seed': 42}

    def test_config_exposes_saved_revision_ids_and_current_revision(self):
        (self.folder / 'revisions' / 'unfinished.json').write_text('{}')
        status, config = self.request('GET', '/api/config')
        self.assertEqual(status, 200)
        self.assertEqual(len(config['collections']), 1)
        entry = config['collections'][0]
        self.assertEqual(entry['id'], self.identity)
        self.assertEqual(entry['current_revision'], self.old_revision)
        self.assertCountEqual(entry['revisions'], [self.old_revision, self.current_revision])

    def test_explicit_revision_survives_current_revision_change(self):
        status, config = self.request('GET', '/api/config')
        self.assertEqual(status, 200)
        selected_revision = config['collections'][0]['current_revision']
        self.set_current(self.current_revision)
        payload = self.generation_request()
        payload['collection_revision'] = selected_revision
        status, result = self.request('POST', '/api/generate', payload)
        self.assertEqual(status, 200, result)
        self.assertTrue(result['bodies'])
        self.assertEqual(result['collection'], self.original)
        self.assertEqual(serve.collection(self.identity), self.updated)
        self.assertEqual(serve.collection(self.identity, selected_revision), self.original)
        self.render.assert_called_once()

    def test_omitted_revision_uses_current_for_existing_clients(self):
        self.set_current(self.current_revision)
        status, result = self.request('POST', '/api/generate', self.generation_request())
        self.assertEqual(status, 200, result)
        self.assertEqual(result['collection'], self.updated)

    def test_invalid_or_missing_revision_never_falls_back_to_current(self):
        for revision in ('', '../preset', 'x' * 64, 'f' * 64, 42, [], {}):
            with self.subTest(revision=revision):
                payload = self.generation_request()
                payload['collection_revision'] = revision
                status, result = self.request('POST', '/api/generate', payload)
                self.assertEqual(status, 400, result)
                self.assertIn('error', result)
        self.render.assert_not_called()

    def settings_preset(self, name='Small cluster'):
        return {**self.generation_request(), 'name': name, 'collection_revision': self.old_revision}

    def test_settings_presets_persist_inputs_and_replace_by_name(self):
        status, empty = self.request('GET', '/api/generation-settings')
        self.assertEqual((status, empty), (200, {'presets': []}))
        preset = self.settings_preset('  Small cluster  ')
        status, saved = self.request('POST', '/api/generation-settings', preset)
        self.assertEqual(status, 200, saved)
        preset['name'] = 'Small cluster'
        self.assertEqual(saved, preset)
        files = list((self.root / 'generation_settings').glob('*.json'))
        self.assertEqual(len(files), 1)
        self.assertEqual(json.loads(files[0].read_bytes()), preset)
        self.set_current(self.current_revision)
        status, loaded = self.request('GET', '/api/generation-settings')
        self.assertEqual((status, loaded), (200, {'presets': [preset]}))
        preset['seed'] = -52
        preset['settings']['function'] = 'spiral'
        status, replaced = self.request('POST', '/api/generation-settings', preset)
        self.assertEqual((status, replaced), (200, preset))
        self.assertEqual(len(list((self.root / 'generation_settings').glob('*'))), 1)
        self.assertEqual(serve.generation_settings.list_presets(self.root), [preset])
        status, other = self.request('POST', '/api/generation-settings', self.settings_preset('Alpha'))
        self.assertEqual(status, 200, other)
        status, loaded = self.request('GET', '/api/generation-settings')
        self.assertEqual((status, loaded), (200, {'presets': [other, preset]}))
        self.render.assert_not_called()

    def test_settings_name_cannot_choose_a_filesystem_path(self):
        preset = self.settings_preset('../nested/name')
        status, saved = self.request('POST', '/api/generation-settings', preset)
        self.assertEqual((status, saved), (200, preset))
        paths = list((self.root / 'generation_settings').iterdir())
        self.assertEqual(len(paths), 1)
        self.assertRegex(paths[0].name, r'^[a-f0-9]{64}\.json$')

    def test_settings_reject_invalid_payloads_without_writing(self):
        invalid = [None, [], {}, {'extra': 1}]
        for field, values in (
                ('name', ('', ' ', 12, 'x' * 121, 'x' * 20000)),
                ('seed', (True, 1.5, 2**53, -(2**53), '42')),
                ('collection', ('../collection', 'f' * 32)),
                ('collection_revision', (None, '', 'f' * 64)),
                ('settings', ([], {}, None))):
            for value in values:
                preset = self.settings_preset()
                preset[field] = value
                invalid.append(preset)
        for field, value in (('margin', -1), ('function', 'unknown'), ('planets', [4, 2]),
                             ('sizes', ['unknown']), ('moons', {}), ('systems', {})):
            preset = self.settings_preset()
            preset['settings'][field] = value
            invalid.append(preset)
        for payload in invalid:
            with self.subTest(payload=payload):
                status, response = self.request('POST', '/api/generation-settings', payload)
                self.assertEqual(status, 400, response)
                self.assertIn('error', response)
        self.assertFalse((self.root / 'generation_settings').exists())

    def test_settings_save_requires_json_and_local_request_header(self):
        for headers, expected in (({'Content-Type': 'application/json'}, 403),
                                  ({'Content-Type': 'text/plain', 'X-Universe-Request': '1'}, 415)):
            with self.subTest(headers=headers):
                status, response = self.request('POST', '/api/generation-settings', self.settings_preset(), headers)
                self.assertEqual(status, expected, response)
        self.assertFalse((self.root / 'generation_settings').exists())

    def test_settings_reports_corrupt_files(self):
        directory = self.root / 'generation_settings'
        directory.mkdir()
        path = directory / ('a' * 64 + '.json')
        path.write_text('{broken')
        status, response = self.request('GET', '/api/generation-settings')
        self.assertEqual(status, 500, response)
        self.assertIn(path.name, response['error'])
        self.assertIn('Cannot load generation settings file', response['error'])


if __name__ == '__main__':
    unittest.main()
