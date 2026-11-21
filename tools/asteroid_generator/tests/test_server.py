import http.client
import json
from pathlib import Path
import sys
import tempfile
import threading
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from serve import BatchServer


class ServerBoundaryTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.server = BatchServer(('127.0.0.1', 0), root=self.temporary.name)
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.thread.start()

    def tearDown(self):
        self.server.shutdown()
        self.server.server_close()
        self.thread.join()
        self.temporary.cleanup()

    def request(self, method, path, payload=None, headers=None):
        connection = http.client.HTTPConnection('127.0.0.1', self.server.server_port, timeout=5)
        try:
            supplied = {'Content-Type': 'application/json'}
            supplied.update(headers or {})
            body = json.dumps(payload) if payload is not None else None
            connection.request(method, path, body=body, headers=supplied)
            response = connection.getresponse()
            return response.status, json.loads(response.read())
        finally:
            connection.close()

    def test_missing_dependencies_explained(self):
        status, data = self.request('GET', '/api/config')
        self.assertEqual(status, 200)
        self.assertFalse(data['ready'])
        self.assertTrue(data['dependency_errors'])

    def test_host_and_origin_rejected(self):
        for headers in ({'Host': 'example.com'}, {'Origin': 'https://example.com'},
                        {'Sec-Fetch-Site': 'cross-site'}):
            with self.subTest(headers=headers):
                self.assertEqual(self.request('POST', '/api/jobs', {}, headers)[0], 403)
        self.assertFalse(self.server.jobs)

    def test_json_required_and_unknown_settings_rejected(self):
        self.assertEqual(self.request('POST', '/api/jobs', {}, {'Content-Type': 'text/plain'})[0], 415)
        self.assertEqual(self.request('POST', '/api/jobs', {'OUTPUT_PATH': '../escape'})[0], 400)
        self.assertEqual(self.request('POST', '/api/jobs', {'asteroid_count': True})[0], 400)
        self.assertEqual(self.request('POST', '/api/jobs', {'padding': 'x' * 17000})[0], 413)
        self.assertFalse(self.server.jobs)

    def test_paths_not_served_and_unknown_cancel_rejected(self):
        for path in ('/../serve.py', '/batches/', '/files/' + 'a' * 32 + '/request.json'):
            self.assertEqual(self.request('GET', path)[0], 404)
        self.assertEqual(self.request('POST', '/api/jobs/' + 'a' * 32 + '/cancel', {})[0], 404)

    def test_unfinished_jobs_are_not_downloadable(self):
        job_id = 'a' * 32
        self.server.jobs[job_id] = {'id': job_id, 'status': 'running'}
        self.assertEqual(self.request('GET', f'/files/{job_id}/atlas.png')[0], 404)

    def test_material_presets_save_history_and_conflict(self):
        status, listing = self.request('GET', '/api/material-presets')
        self.assertEqual(status, 200)
        original = listing['presets'][0]
        payload = {'id': None, 'base_revision': 0, 'name': 'Copper', 'materials': original['materials']}
        payload['materials']['Ore5'].update(use_original=False, color='#ff8844')
        status, saved = self.request('POST', '/api/material-presets', payload)
        self.assertEqual(status, 200)
        payload.update(id=saved['id'], base_revision=1)
        payload['materials']['Ore5']['color'] = '#44aaff'
        self.assertEqual(self.request('POST', '/api/material-presets', payload)[0], 200)
        self.assertEqual(self.request('POST', '/api/material-presets', payload)[0], 409)
        status, older = self.request('GET', f"/api/material-presets/{saved['id']}?revision=1")
        self.assertEqual(status, 200)
        self.assertEqual(older['materials']['Ore5']['color'], '#ff8844')
        self.assertEqual(self.request('POST', '/api/material-presets', payload,
                                      {'Origin': 'https://example.com'})[0], 403)

    def test_batch_admission_owns_preset_snapshot(self):
        original = self.server.material_presets.get('default')
        saved = self.server.material_presets.save({'id': None, 'base_revision': 0, 'name': 'Pinned',
                                                   'materials': original['materials']})
        with patch.object(self.server, 'dependency_errors', return_value=[]), patch.object(self.server, 'run_batch'):
            status, job = self.request('POST', '/api/jobs', {'material_preset_id': saved['id']})
            self.assertEqual(status, 202)
            self.server.worker.join(timeout=5)
        changed = saved['materials']
        changed['Ore5'].update(use_original=False, color='#ff0000')
        self.server.material_presets.save({'id': saved['id'], 'base_revision': 1, 'name': 'Pinned', 'materials': changed})
        request = json.loads((self.server.batch_dir / job['id'] / 'request.json').read_text())
        self.assertEqual(request['config']['material_preset_revision'], 1)
        self.assertEqual(request['material_preset']['revision'], 1)
        self.assertTrue(request['material_preset']['materials']['Ore5']['use_original'])
        self.assertEqual(self.server.snapshot(job['id'])['material_preset'], request['material_preset'])


if __name__ == '__main__':
    unittest.main()
