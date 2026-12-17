import json
import unittest
from unittest.mock import patch

from batch_server_test import BatchServerTest


class ServerBoundaryTests(BatchServerTest):
    def test_rectangular_batch_preserves_appearance_and_dimensions(self):
        status, data = self.request('GET', '/api/config')
        self.assertEqual(status, 200)
        self.assertFalse(data['ready'])
        self.assertTrue(data['dependency_errors'])

        presets = data['appearance_presets']
        self.assertEqual(presets['pixel-art-dusty-space']['outline_colors'], ['#000000', '#ffffff'])
        self.assertNotIn('outline_colors', presets['realistic'])
        self.assertNotIn('use_antialiasing', presets['pixel-art-dusty-space'])
        payload = {'template': 'pixel-art-dusty-space', 'resolution': '64x128',
                   'frame_count': 2, 'generate_compounds': False,
                   'appearance_settings': {'outline_colors': ['#000000'], 'trim_pixel_edges': 0}}
        with patch.object(self.server, 'dependency_errors', return_value=[]), patch.object(self.server, 'run_batch'):
            status, job = self.request('POST', '/api/jobs', payload)
            self.assertEqual(status, 202)
            self.server.worker.join(timeout=5)
        expected = {**presets['pixel-art-dusty-space'], **payload['appearance_settings']}
        self.assertEqual(job['effective_config']['appearance_settings'], expected)
        saved = json.loads((self.server.batch_dir / job['id'] / 'request.json').read_text())
        self.assertEqual(saved['config'], job['effective_config'])
        self.assertEqual(saved['config']['resolution'], '64x128')
        self.assertEqual(job['progress']['total'], 34)
        status, restored = self.request('GET', f"/api/jobs/{job['id']}")
        self.assertEqual(status, 200)
        self.assertEqual(restored['effective_config']['appearance_settings'], expected)

    def test_invalid_submissions_never_create_jobs(self):
        payload = {'template': 'realistic', 'appearance_settings': {'outline_colors': ['#ffffff']}}
        self.assertEqual(self.request('POST', '/api/jobs', payload)[0], 400)
        for headers in ({'Host': 'example.com'}, {'Origin': 'https://example.com'},
                        {'Sec-Fetch-Site': 'cross-site'}):
            with self.subTest(headers=headers):
                self.assertEqual(self.request('POST', '/api/jobs', {}, headers)[0], 403)
        self.assertEqual(self.request('POST', '/api/jobs', {}, {'Content-Type': 'text/plain'})[0], 415)
        self.assertEqual(self.request('POST', '/api/jobs', {'OUTPUT_PATH': '../escape'})[0], 400)
        self.assertEqual(self.request('POST', '/api/jobs', {'asteroid_count': True})[0], 400)
        self.assertEqual(self.request('POST', '/api/jobs', {'padding': 'x' * 33000})[0], 413)
        self.assertFalse(self.server.jobs)

    def test_paths_not_served_and_unknown_cancel_rejected(self):
        for path in ('/../serve.py', '/batches/', '/files/' + 'a' * 32 + '/request.json'):
            self.assertEqual(self.request('GET', path)[0], 404)
        self.assertEqual(self.request('POST', '/api/jobs/' + 'a' * 32 + '/cancel', {})[0], 404)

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

    def test_small_preset_admission_uses_actual_variant_budget_and_pins_members(self):
        original = self.server.material_presets.get('default')['materials']
        names = ('Ore1', 'Ore2', 'BlackCrystal', 'BlueCrystal', 'GreenCrystal')
        status, preset = self.request('POST', '/api/material-presets', {
            'id': None, 'base_revision': 0, 'name': 'Two ores three crystals',
            'materials': {name: original[name] for name in names},
        })
        self.assertEqual(status, 200)
        with patch.object(self.server, 'dependency_errors', return_value=[]), patch.object(self.server, 'run_batch'):
            status, job = self.request('POST', '/api/jobs', {
                'material_preset_id': preset['id'], 'asteroid_count': 16,
                'frame_count': 32, 'resolution': 32,
            })
            self.assertEqual(status, 202, job)
            self.server.worker.join(timeout=5)
        self.assertEqual(job['progress']['total'], 3072)
        self.server.material_presets.save({
            'id': preset['id'], 'base_revision': 1, 'name': preset['name'], 'materials': {},
        })
        request = json.loads((self.server.batch_dir / job['id'] / 'request.json').read_text())
        self.assertEqual(request['config']['material_preset_revision'], 1)
        self.assertEqual(request['material_preset'], self.server.snapshot(job['id'])['material_preset'])
        self.assertEqual(set(request['material_preset']['materials']), set(names))
        self.assertEqual(request['material_preset']['revision'], 1)
        self.assertEqual(self.server.snapshot(job['id'])['progress']['total'], 3072)

    def test_large_preset_is_rejected_before_starting_renderer(self):
        original = self.server.material_presets.get('default')['materials']['Ore1']
        preset = self.server.material_presets.save({
            'id': None, 'base_revision': 0, 'name': 'Many ores',
            'materials': {f'Ore{index}': dict(original, source_family='Ore1') for index in range(1, 65)},
        })
        with patch.object(self.server, 'dependency_errors', return_value=[]), patch.object(self.server, 'run_batch') as render:
            status, _ = self.request('POST', '/api/jobs', {
                'material_preset_id': preset['id'], 'frame_count': 64, 'resolution': 32,
            })
            self.assertEqual(status, 400)
            render.assert_not_called()
        self.assertFalse(self.server.jobs)
        self.assertFalse(list(self.server.batch_dir.iterdir()))

    def test_empty_preset_pair_progress_counts_only_plain(self):
        preset = self.server.material_presets.save({
            'id': None, 'base_revision': 0, 'name': 'Rock only', 'materials': {},
        })
        with patch.object(self.server, 'dependency_errors', return_value=[]), patch.object(self.server, 'run_batch'):
            status, job = self.request('POST', '/api/jobs', {
                'material_preset_id': preset['id'], 'variants': 'pair',
            })
            self.assertEqual(status, 202)
            self.server.worker.join(timeout=5)
        self.assertEqual(job['progress']['total'], 8)


if __name__ == '__main__':
    unittest.main()
