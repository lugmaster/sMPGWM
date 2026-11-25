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

    def request(self, method, path, payload=None):
        connection = HTTPConnection('127.0.0.1', self.server.server_port, timeout=5)
        try:
            connection.request(method, path, body=None if payload is None else encode(payload),
                               headers={'Content-Type': 'application/json'})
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


if __name__ == '__main__':
    unittest.main()
