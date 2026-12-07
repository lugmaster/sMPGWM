import http.client
import json
from pathlib import Path
import sys
import tempfile
import threading
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))

from batch_config import resolve_seeds
from bulk_runs import seed_triples, unique_batch
from serve import BatchServer


class BulkRunTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.server = BatchServer(('127.0.0.1', 0), root=self.temporary.name)
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.thread.start()
        self.release = threading.Event()
        self.started = threading.Event()
        preset = json.loads((ROOT / 'material_presets/9117f5bd646e49309e2a9e38a71799ea/revisions/000006.json').read_text())
        config, seeds = resolve_seeds({
            'asteroid_count': 4, 'compound_seed': 1703693642,
            'compound_seam_blur': 0.5, 'compound_seam_width': 1,
            'material_preset_id': preset['id'], 'material_preset_revision': 6,
        }, len(preset['materials']))
        self.template = {'config': config, 'seeds': seeds, 'material_preset': preset}

    def tearDown(self):
        self.release.set()
        self.server.close_jobs()
        self.server.shutdown()
        self.server.server_close()
        self.thread.join()
        self.temporary.cleanup()

    def request(self, method, path, payload=None):
        connection = http.client.HTTPConnection('127.0.0.1', self.server.server_port, timeout=30)
        try:
            connection.request(method, path, body=json.dumps(payload) if payload is not None else None,
                               headers={'Content-Type': 'application/json'})
            response = connection.getresponse()
            return response.status, json.loads(response.read())
        finally:
            connection.close()

    def blocked_render(self, job_id):
        self.server.update(job_id, status='running')
        self.started.set()
        if not self.release.wait(30):
            raise RuntimeError('Test renderer was not released.')
        self.server.update(job_id, status='cancelled' if self.server.cancel_event.is_set() else 'completed')

    def test_500_batches_preserve_template_and_have_unique_asteroid_seeds(self):
        with patch.object(self.server, 'dependency_errors', return_value=[]), \
                patch.object(self.server, 'run_batch', side_effect=self.blocked_render):
            status, run = self.request('POST', '/api/bulk-runs', {'request': self.template, 'count': 500})
            self.assertEqual(status, 202, run)
            self.assertTrue(self.started.wait(5))
            seen = set(zip(self.template['seeds']['style'], self.template['seeds']['shape'],
                           self.template['seeds']['spin']))
            indices = set()
            for directory in self.server.batch_dir.iterdir():
                saved = json.loads((directory / 'request.json').read_text())
                job = json.loads((directory / 'job.json').read_text())
                self.assertEqual(job['bulk_run_id'], run['id'])
                indices.add(job['bulk_index'])
                self.assertEqual(saved['material_preset'], self.template['material_preset'])
                for key, value in self.template['config'].items():
                    if key not in ('shape_seed', 'style_seed', 'spin_seed'):
                        self.assertEqual(saved['config'][key], value, key)
                _, expected_seeds = resolve_seeds(saved['config'], 7)
                self.assertEqual(saved['seeds'], expected_seeds)
                for triple in zip(saved['seeds']['style'], saved['seeds']['shape'], saved['seeds']['spin']):
                    self.assertNotIn(triple, seen)
                    seen.add(triple)
            self.assertEqual(indices, set(range(1, 501)))
            self.assertEqual(len(seen), 2004)
            self.assertEqual(self.request('POST', '/api/jobs', {})[0], 409)
            self.assertEqual(self.request('POST', '/api/bulk-runs', {'request': self.template, 'count': 1})[0], 409)
            first = self.request('GET', f"/api/jobs?bulk_run_id={run['id']}&limit=50&offset=0")[1]
            last = self.request('GET', f"/api/jobs?bulk_run_id={run['id']}&limit=50&offset=450")[1]
            self.assertEqual(first['total'], 500)
            self.assertEqual(len(last['jobs']), 50)
            self.assertFalse({job['id'] for job in first['jobs']} & {job['id'] for job in last['jobs']})
            self.assertEqual(self.request('POST', f"/api/bulk-runs/{run['id']}/cancel", {})[0], 200)
            self.release.set()
            self.server.worker.join(10)
            self.assertFalse(self.server.worker.is_alive())
        summary = self.request('GET', f"/api/bulk-runs/{run['id']}")[1]
        self.assertEqual(summary['cancelled'], 500)
        self.assertEqual(summary['queued'], 0)
        self.assertIsNone(summary['active_job_id'])
        restarted = BatchServer(('127.0.0.1', 0), root=self.temporary.name)
        try:
            self.assertEqual(restarted.bulk_snapshot(run['id'])['cancelled'], 500)
        finally:
            restarted.server_close()

    def test_queue_continues_after_failure_and_can_cancel_one_queued_batch(self):
        rendered = []

        def render(job_id):
            rendered.append(job_id)
            self.server.update(job_id, status='running')
            if len(rendered) == 1:
                self.started.set()
                self.release.wait(10)
                self.server.update(job_id, status='failed', error='Fixture failure')
            else:
                self.server.update(job_id, status='completed')

        with patch.object(self.server, 'dependency_errors', return_value=[]), \
                patch.object(self.server, 'run_batch', side_effect=render):
            status, run = self.request('POST', '/api/bulk-runs', {'request': self.template, 'count': 3})
            self.assertEqual(status, 202)
            self.assertTrue(self.started.wait(5))
            jobs = self.request('GET', f"/api/jobs?bulk_run_id={run['id']}")[1]['jobs']
            second = next(job for job in jobs if job['bulk_index'] == 2)
            self.assertEqual(self.request('POST', f"/api/jobs/{second['id']}/cancel", {})[1]['status'], 'cancelled')
            self.release.set()
            self.server.worker.join(10)
            self.assertFalse(self.server.worker.is_alive())
        summary = self.request('GET', f"/api/bulk-runs/{run['id']}")[1]
        self.assertEqual((summary['completed'], summary['failed'], summary['cancelled']), (1, 1, 1))
        self.assertEqual(len(rendered), 2)

    def test_invalid_requests_do_not_create_jobs(self):
        for count in (0, 501, True, 2.5, '500'):
            with self.subTest(count=count):
                self.assertEqual(self.request('POST', '/api/bulk-runs', {'request': self.template, 'count': count})[0], 400)
        mismatched = json.loads(json.dumps(self.template))
        mismatched['material_preset']['revision'] = 5
        self.assertEqual(self.request('POST', '/api/bulk-runs', {'request': mismatched, 'count': 2})[0], 400)
        for request in (None, [], {}, {'config': []}):
            self.assertEqual(self.request('POST', '/api/bulk-runs', {'request': request, 'count': 2})[0], 400)
        for query in ('offset=-1', 'limit=0', 'offset=oops', 'bulk_run_id=../bad'):
            self.assertEqual(self.request('GET', f'/api/jobs?{query}')[0], 400)
        self.assertFalse(self.server.jobs)
        self.assertFalse(list(self.server.batch_dir.iterdir()))

    def test_random_compound_seed_is_chosen_once(self):
        self.template['config']['compound_seed'] = None
        with patch.object(self.server, 'dependency_errors', return_value=[]), \
                patch.object(self.server, 'run_batch', side_effect=lambda job_id: self.server.update(job_id, status='completed')):
            status, run = self.request('POST', '/api/bulk-runs', {'request': self.template, 'count': 4})
            self.assertEqual(status, 202)
            self.server.worker.join(10)
        seeds = {job['effective_config']['compound_seed'] for job in self.server.jobs.values()}
        self.assertEqual(seeds, {run['compound_seed']})
        self.assertIsInstance(run['compound_seed'], int)

    def test_seed_collision_with_a_derived_shape_is_redrawn(self):
        candidate = dict(self.template['config'], style_seed=10, shape_seed=20, spin_seed=30)
        _, seeds = resolve_seeds(candidate, 7)
        used = {(10, seeds['shape'][2], 30)}
        with patch('bulk_runs.secrets.randbelow', side_effect=[10, 20, 30, 11, 21, 31]):
            effective, generated = unique_batch(self.template['config'], 7, used)
        self.assertEqual((effective['style_seed'], effective['shape_seed'], effective['spin_seed']), (11, 21, 31))
        self.assertEqual(len(used), 5)
        self.assertTrue(seed_triples(generated).issubset(used))

    def test_saved_batch_seeds_are_reserved_after_restart(self):
        with patch.object(self.server, 'dependency_errors', return_value=[]), \
                patch.object(self.server, 'run_batch', side_effect=lambda job_id: self.server.update(job_id, status='completed')):
            status, _ = self.request('POST', '/api/bulk-runs', {'request': self.template, 'count': 1})
            self.assertEqual(status, 202)
            self.server.worker.join(10)
        saved = next(self.server.batch_dir.glob('*/request.json'))
        expected = seed_triples(json.loads(saved.read_text())['seeds'])
        restarted = BatchServer(('127.0.0.1', 0), root=self.temporary.name)
        try:
            self.assertTrue(expected.issubset(restarted.used_seed_triples()))
        finally:
            restarted.server_close()


if __name__ == '__main__':
    unittest.main()
