"""Loopback-only HTTP interface for Blender asteroid batches and atlas exports."""

from __future__ import annotations

import argparse
from copy import deepcopy
from datetime import datetime, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import threading
from urllib.parse import parse_qs, urlsplit
import uuid
import webbrowser

ROOT = Path(__file__).resolve().parent
try:
    import PIL
except ImportError:
    if sys.version_info[:2] == (3, 13):
        sys.path.insert(0, str(ROOT / 'python_deps'))
    import PIL

from atlas import assemble_atlas
from appearance_settings import APPEARANCE_PRESETS
from batch_config import DEFAULTS, atlas_layout, resolve_seeds, validate_config, variants_per_asteroid
from material_presets import MaterialPresetStore, validate_snapshot
from bulk_runs import compact_job, seed_triples, summarize_run, unique_batch

from compound_atlas import build_compound_atlas

ACTIVE = {'queued', 'running', 'assembling', 'compounding'}
JOB_ID = re.compile(r'^[a-f0-9]{32}$')
MAX_REQUEST = 32 * 1024


def now():
    return datetime.now(timezone.utc).isoformat()


def write_json(path, value):
    temporary = path.with_suffix('.tmp')
    temporary.write_text(json.dumps(value, indent=2), encoding='utf-8')
    temporary.replace(path)


def find_blender(explicit=None):
    if explicit or os.environ.get('ASTEROID_BLENDER'):
        return Path(explicit or os.environ['ASTEROID_BLENDER']).resolve()
    base = Path(os.environ.get('PROGRAMFILES', 'C:/Program Files')) / 'Blender Foundation'
    candidates = sorted(base.glob('Blender */blender.exe'), reverse=True)
    return candidates[0] if candidates else Path('C:/Program Files/Blender Foundation/Blender 5.3/blender.exe')


class BatchServer(ThreadingHTTPServer):
    daemon_threads = True
    allow_reuse_address = False

    def __init__(self, address, blender=None, root=ROOT):
        self.root = Path(root).resolve()
        self.blender = find_blender(blender)
        self.batch_dir = self.root / 'batches'
        self.batch_dir.mkdir(exist_ok=True)
        self.lock = threading.RLock()
        self.jobs = {}
        self.active_id = None
        self.active_bulk_id = None
        self.process = None
        self.worker = None
        self.cancel_event = threading.Event()
        self.bulk_cancel_event = threading.Event()
        self.material_presets = MaterialPresetStore(self.root / 'material_presets')
        super().__init__(address, Handler)
        for path in self.batch_dir.glob('*/job.json'):
            try:
                job = json.loads(path.read_text(encoding='utf-8'))
                if not JOB_ID.fullmatch(job['id']) or job['id'] != path.parent.name:
                    continue
                if (not isinstance(job.get('created_at'), str)
                        or not isinstance(job.get('progress'), dict)
                        or not isinstance(job.get('config'), dict)
                        or job.get('status') not in ACTIVE | {'completed', 'failed', 'cancelled'}):
                    continue
                if 'bulk_run_id' in job or 'bulk_index' in job:
                    if (type(job.get('bulk_run_id')) is not str or not JOB_ID.fullmatch(job['bulk_run_id'])
                            or type(job.get('bulk_index')) is not int or not 1 <= job['bulk_index'] <= 500
                            or not isinstance(job.get('effective_config'), dict)):
                        continue
                if job['status'] in ACTIVE:
                    if job['status'] == 'compounding':
                        job.update(compound_status='failed', compound_error='The server stopped during compounding.')
                    job.update(status='failed', error='The server stopped before this batch finished.')
                    write_json(path, job)
                self.jobs[job['id']] = job
            except (OSError, ValueError, KeyError, TypeError):
                continue

    def dependency_errors(self):
        required = [self.blender, self.root / 'asteroid_workshop.blend',
                    self.root / 'extra_mesh_objects' / '__init__.py',
                    self.root / 'upstream' / 'textures', self.root / 'upstream' / 'palettes']
        return [f'Missing: {path}' for path in required if not path.exists()]

    def snapshot(self, job_id):
        with self.lock:
            if job_id not in self.jobs:
                raise KeyError('Batch not found.')
            return deepcopy(self.jobs[job_id])

    def update(self, job_id, **values):
        with self.lock:
            self.jobs[job_id].update(values)
            write_json(self.batch_dir / job_id / 'job.json', self.jobs[job_id])

    def submit(self, payload):
        config = validate_config(payload)
        with self.lock:
            if self.active_id is not None or self.active_bulk_id is not None:
                raise RuntimeError('A batch is already running. Wait for it or cancel it first.')
            preset = self.material_presets.get(config['material_preset_id'], config['material_preset_revision'])
            material_count = len(preset['materials'])
            effective, seeds = resolve_seeds(config, material_count)
            layout = atlas_layout(effective, effective['asteroid_count'] * variants_per_asteroid(effective, material_count))
            effective['material_preset_revision'] = preset['revision']
            errors = self.dependency_errors()
            if errors:
                raise RuntimeError(' '.join(errors))
            job_id = uuid.uuid4().hex
            directory = self.batch_dir / job_id
            directory.mkdir()
            job = {'id': job_id, 'status': 'queued', 'config': config,
                   'effective_config': effective, 'created_at': now(), 'log': '', 'error': None,
                   'material_preset': preset,
                   'progress': {'completed': 0, 'total': layout['frame_count'], 'message': 'Starting Blender'},
                   'result': None}
            write_json(directory / 'request.json', {'config': effective, 'seeds': seeds, 'material_preset': preset})
            self.jobs[job_id] = job
            write_json(directory / 'job.json', job)
            self.active_id = job_id
            self.cancel_event.clear()
            self.worker = threading.Thread(target=self.run_batch, args=(job_id,), daemon=True)
            self.worker.start()
            return deepcopy(job)

    def list_jobs(self, offset=0, limit=50, bulk_run_id=None):
        if type(offset) is not int or offset < 0 or type(limit) is not int or not 1 <= limit <= 100:
            raise ValueError('offset must be nonnegative and limit must be between 1 and 100.')
        if bulk_run_id is not None and (type(bulk_run_id) is not str or not JOB_ID.fullmatch(bulk_run_id)):
            raise ValueError('Invalid bulk run ID.')
        with self.lock:
            jobs = list(self.jobs.values())
            if bulk_run_id is not None:
                jobs = [job for job in jobs if job.get('bulk_run_id') == bulk_run_id]
                jobs.sort(key=lambda job: job['bulk_index'])
            else:
                jobs.sort(key=lambda job: job['created_at'], reverse=True)
            return {'jobs': [compact_job(job) for job in jobs[offset:offset + limit]],
                    'total': len(jobs), 'offset': offset, 'limit': limit}

    def bulk_snapshot(self, run_id):
        with self.lock:
            jobs = [job for job in self.jobs.values() if job.get('bulk_run_id') == run_id]
            if not jobs:
                raise KeyError('Bulk run not found.')
            return summarize_run(run_id, jobs, self.active_id)

    def list_bulk_runs(self):
        with self.lock:
            grouped = {}
            for job in self.jobs.values():
                if job.get('bulk_run_id'):
                    grouped.setdefault(job['bulk_run_id'], []).append(job)
            runs = [summarize_run(run_id, jobs, self.active_id) for run_id, jobs in grouped.items()]
            runs.sort(key=lambda run: run['created_at'], reverse=True)
            return {'runs': runs}

    def used_seed_triples(self):
        used = set()
        for job in self.jobs.values():
            try:
                request = json.loads((self.batch_dir / job['id'] / 'request.json').read_text(encoding='utf-8'))
                triples = seed_triples(request.get('seeds'))
            except (OSError, ValueError, TypeError, AttributeError):
                triples = set()
            if not triples:
                config = job.get('effective_config', {})
                if all(type(config.get(kind + '_seed')) is int for kind in ('style', 'shape', 'spin')):
                    try:
                        preset = job.get('material_preset') or {}
                        _, seeds = resolve_seeds(config, len(preset.get('materials', {})))
                        triples = seed_triples(seeds)
                    except (ValueError, TypeError):
                        pass
            used.update(triples)
        return used

    def submit_bulk(self, payload):
        if type(payload) is not dict or set(payload) != {'request', 'count'}:
            raise ValueError('Bulk submission requires request and count.')
        count = payload['count']
        if type(count) is not int or not 1 <= count <= 500:
            raise ValueError('Bulk count must be between 1 and 500.')
        request = payload['request']
        if type(request) is not dict or type(request.get('config')) is not dict:
            raise ValueError('request must contain a config object.')
        config = validate_config(request['config'])
        with self.lock:
            if self.active_id is not None or self.active_bulk_id is not None:
                raise RuntimeError('A batch or bulk run is already running. Wait for it or cancel it first.')
            if 'material_preset' in request:
                preset = validate_snapshot(request['material_preset'])
                if (preset['id'] != config['material_preset_id']
                        or preset['revision'] != config['material_preset_revision']):
                    raise ValueError('Material preset snapshot does not match the request settings.')
            else:
                preset = self.material_presets.get(config['material_preset_id'], config['material_preset_revision'])
            material_count = len(preset['materials'])
            config = validate_config(config, material_count)
            config['material_preset_revision'] = preset['revision']
            config, template_seeds = resolve_seeds(config, material_count)
            errors = self.dependency_errors()
            if errors:
                raise RuntimeError(' '.join(errors))
            used = self.used_seed_triples()
            used.update(seed_triples(request.get('seeds')))
            used.update(seed_triples(template_seeds))
            plans = [unique_batch(config, material_count, used) for _ in range(count)]
            layout = atlas_layout(config, config['asteroid_count'] * variants_per_asteroid(config, material_count))
            run_id = uuid.uuid4().hex
            job_ids = []
            for index, (effective, seeds) in enumerate(plans, 1):
                job_id = uuid.uuid4().hex
                directory = self.batch_dir / job_id
                job = {'id': job_id, 'bulk_run_id': run_id, 'bulk_index': index,
                       'status': 'queued', 'config': deepcopy(effective), 'effective_config': effective,
                       'created_at': now(), 'log': '', 'error': None, 'material_preset': deepcopy(preset),
                       'progress': {'completed': 0, 'total': layout['frame_count'],
                                    'message': f'Queued batch {index} / {count}'}, 'result': None}
                try:
                    directory.mkdir()
                    write_json(directory / 'request.json', {'config': effective, 'seeds': seeds, 'material_preset': preset})
                    write_json(directory / 'job.json', job)
                except OSError as error:
                    message = f'Unable to save bulk run: {error}'
                    for saved_id in job_ids:
                        try:
                            self.update(saved_id, status='failed', error=message)
                        except OSError:
                            pass
                    raise RuntimeError(message) from error
                self.jobs[job_id] = job
                job_ids.append(job_id)
            self.active_bulk_id = run_id
            self.bulk_cancel_event.clear()
            self.worker = threading.Thread(target=self.run_bulk, args=(run_id, job_ids), daemon=True)
            self.worker.start()
            return self.bulk_snapshot(run_id)

    def run_bulk(self, run_id, job_ids):
        try:
            for job_id in job_ids:
                with self.lock:
                    if self.bulk_cancel_event.is_set():
                        break
                    if self.jobs[job_id]['status'] != 'queued':
                        continue
                    self.active_id = job_id
                    self.cancel_event.clear()
                    self.update(job_id, progress={**self.jobs[job_id]['progress'], 'message': 'Starting Blender'})
                try:
                    self.run_batch(job_id)
                except Exception as error:
                    self.update(job_id, status='failed', error=str(error))
                finally:
                    with self.lock:
                        self.active_id = None
        finally:
            with self.lock:
                self.active_bulk_id = None
                self.active_id = None

    def cancel_bulk(self, run_id):
        with self.lock:
            self.bulk_snapshot(run_id)
            if self.active_bulk_id == run_id:
                self.bulk_cancel_event.set()
            for job_id, job in self.jobs.items():
                if job.get('bulk_run_id') != run_id or job['status'] not in ACTIVE:
                    continue
                self.cancel(job_id)
            return self.bulk_snapshot(run_id)

    def cancel(self, job_id):
        with self.lock:
            job = self.snapshot(job_id)
            if self.active_id == job_id and job['status'] in ACTIVE:
                self.cancel_event.set()
                if self.process and self.process.poll() is None:
                    self.process.terminate()
                self.update(job_id, progress={**job['progress'], 'message': 'Cancelling batch'})
            elif job['status'] == 'queued':
                self.update(job_id, status='cancelled', progress={**job['progress'], 'message': 'Cancelled'})
            return self.snapshot(job_id)

    def run_batch(self, job_id):
        directory = self.batch_dir / job_id
        process = None
        timer = None
        timed_out = threading.Event()
        try:
            self.update(job_id, status='running')
            command = [str(self.blender), '-b', str(self.root / 'asteroid_workshop.blend'),
                       '--python-exit-code', '1', '--python', str(self.root / 'batch_runner.py'),
                       '--', str(directory / 'request.json')]
            with self.lock:
                if self.cancel_event.is_set():
                    self.update(job_id, status='cancelled')
                    return
                process = subprocess.Popen(command, cwd=self.root, stdout=subprocess.PIPE,
                                           stderr=subprocess.STDOUT, text=True, encoding='utf-8', errors='replace',
                                           creationflags=subprocess.CREATE_NO_WINDOW if os.name == 'nt' else 0)
                self.process = process

            def deadline():
                if process.poll() is None:
                    timed_out.set()
                    process.kill()

            timer = threading.Timer(1800, deadline)
            timer.daemon = True
            timer.start()
            with (directory / 'blender.log').open('w', encoding='utf-8') as log_file:
                for line in process.stdout:
                    log_file.write(line)
                    with self.lock:
                        self.jobs[job_id]['log'] = (self.jobs[job_id]['log'] + line)[-16000:]
                    if line.startswith('ASTEROID_EVENT '):
                        event = json.loads(line[len('ASTEROID_EVENT '):])
                        progress = self.snapshot(job_id)['progress']
                        self.update(job_id, progress={**progress, **event})
            returncode = process.wait()
            if self.cancel_event.is_set():
                self.update(job_id, status='cancelled')
                return
            if timed_out.is_set():
                raise RuntimeError('Blender exceeded the 30 minute batch limit.')
            if returncode:
                raise RuntimeError(f'Blender exited with code {returncode}. See the render log.')
            progress = self.snapshot(job_id)['progress']
            self.update(job_id, status='assembling', progress={**progress, 'message': 'Assembling atlas'})
            result = assemble_atlas(directory / 'rendered' / 'render_manifest.json', directory,
                                    self.snapshot(job_id)['effective_config'])
            result.update(atlas_url=f'/files/{job_id}/atlas.png', metadata_url=f'/files/{job_id}/atlas.json')
            self.update(job_id, result=result)
            config = self.snapshot(job_id)['effective_config']
            if config.get('generate_compounds'):
                self.update(job_id, status='compounding', compound_status='running',
                            progress={'completed': 0, 'total': 0, 'message': 'Composing compounds'})
                def progress(completed, total):
                    self.update(job_id, progress={'completed': completed, 'total': total,
                                                 'message': f'Composing compounds {completed} / {total}'})
                compounds = build_compound_atlas(
                    directory / 'atlas.json', seed=config['compound_seed'],
                    columns=config['compound_columns'], overlap=config['compound_overlap'],
                    seam_blur=config['compound_seam_blur'], seam_width=config['compound_seam_width'],
                    cancel=self.cancel_event.is_set, progress=progress)
                compounds.update(atlas_url=f'/files/{job_id}/compounds/atlas.png',
                                 metadata_url=f'/files/{job_id}/compounds/atlas.json')
                self.update(job_id, compound_result=compounds, compound_status='completed')
            self.update(job_id, status='cancelled' if self.cancel_event.is_set() else 'completed')
        except Exception as error:
            if self.snapshot(job_id).get('status') == 'compounding':
                self.update(job_id, compound_status='cancelled' if self.cancel_event.is_set() else 'failed',
                            compound_error=str(error))
            self.update(job_id, status='cancelled' if self.cancel_event.is_set() else 'failed', error=str(error))
        finally:
            if timer:
                timer.cancel()
            if process:
                if process.poll() is None:
                    process.kill()
                process.wait()
                if process.stdout:
                    process.stdout.close()
            with self.lock:
                self.process = None
                self.active_id = None

    def close_jobs(self):
        with self.lock:
            if self.active_bulk_id:
                self.cancel_bulk(self.active_bulk_id)
            elif self.active_id:
                self.cancel(self.active_id)
        if self.worker:
            self.worker.join(timeout=10)


class Handler(BaseHTTPRequestHandler):
    def setup(self):
        super().setup()
        self.connection.settimeout(10)

    def log_message(self, format, *args):
        pass

    def send(self, status, data, content_type='application/json'):
        if content_type == 'application/json':
            data = json.dumps(data).encode('utf-8')
        self.send_response(status)
        self.send_header('Content-Type', content_type)
        self.send_header('Content-Length', str(len(data)))
        self.send_header('Cache-Control', 'no-store')
        self.send_header('X-Content-Type-Options', 'nosniff')
        self.send_header('Content-Security-Policy', "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'")
        self.end_headers()
        try:
            self.wfile.write(data)
        except (BrokenPipeError, ConnectionResetError):
            pass

    def allowed(self):
        port = self.server.server_port
        host = self.headers.get('Host', '')
        if host not in (f'127.0.0.1:{port}', f'localhost:{port}'):
            self.send(403, {'error': 'Only localhost requests are allowed.'})
            return False
        origin = self.headers.get('Origin')
        if origin and origin != f'http://{host}':
            self.send(403, {'error': 'Cross-origin requests are not allowed.'})
            return False
        if self.headers.get('Sec-Fetch-Site') == 'cross-site':
            self.send(403, {'error': 'Cross-site requests are not allowed.'})
            return False
        return True

    def do_GET(self):
        if not self.allowed():
            return
        path = urlsplit(self.path).path
        if path == '/api/material-presets':
            try:
                self.send(200, {'presets': self.server.material_presets.list_presets()})
            except (ValueError, OSError) as error:
                self.send(400, {'error': str(error)})
        elif re.fullmatch(r'/api/material-presets/(default|[a-f0-9]{32})', path):
            try:
                query = parse_qs(urlsplit(self.path).query)
                revision = int(query.get('revision', ['0'])[0])
                self.send(200, self.server.material_presets.get(path.rsplit('/', 1)[1], revision))
            except KeyError:
                self.send(404, {'error': 'Material preset or revision not found.'})
            except (ValueError, OSError) as error:
                self.send(400, {'error': str(error)})
        elif path == '/api/config':
            errors = self.server.dependency_errors()
            self.send(200, {'defaults': DEFAULTS, 'appearance_presets': APPEARANCE_PRESETS,
                            'ready': not errors, 'dependency_errors': errors,
                            'limits': {'max_atlas_dimension': 8192, 'max_atlas_pixels': 16777216, 'max_frames': 4096}})
        elif path == '/api/jobs':
            try:
                query = parse_qs(urlsplit(self.path).query, keep_blank_values=True)
                self.send(200, self.server.list_jobs(
                    int(query.get('offset', ['0'])[0]), int(query.get('limit', ['50'])[0]),
                    query.get('bulk_run_id', [None])[0]))
            except ValueError as error:
                self.send(400, {'error': str(error)})
        elif path == '/api/bulk-runs':
            self.send(200, self.server.list_bulk_runs())
        elif re.fullmatch(r'/api/bulk-runs/[a-f0-9]{32}', path):
            try:
                self.send(200, self.server.bulk_snapshot(path.rsplit('/', 1)[1]))
            except KeyError:
                self.send(404, {'error': 'Bulk run not found.'})
        elif re.fullmatch(r'/api/jobs/[a-f0-9]{32}', path):
            try:
                self.send(200, self.server.snapshot(path.rsplit('/', 1)[1]))
            except KeyError:
                self.send(404, {'error': 'Batch not found.'})
        elif re.fullmatch(r'/files/[a-f0-9]{32}/compounds/atlas\.(png|json)', path):
            _, _, job_id, _, name = path.split('/')
            try:
                job = self.server.snapshot(job_id)
                if not job.get('compound_result'):
                    raise KeyError()
                seed = job['effective_config']['compound_seed']
                if type(seed) is not int or seed < 0:
                    raise KeyError()
                file = self.server.batch_dir / job_id / 'compounds' / f'seed-{seed}' / name
                self.send(200, file.read_bytes(), 'image/png' if name.endswith('.png') else 'application/json; charset=utf-8')
            except (KeyError, OSError):
                self.send(404, {'error': 'Compound atlas not found.'})
        elif re.fullmatch(r'/files/[a-f0-9]{32}/atlas\.(png|json)', path):
            _, _, job_id, name = path.split('/')
            try:
                job = self.server.snapshot(job_id)
                if not job.get('result'):
                    raise KeyError()
                file = self.server.batch_dir / job_id / name
                content_type = 'image/png' if name.endswith('.png') else 'application/json; charset=utf-8'
                self.send(200, file.read_bytes(), content_type)
            except (KeyError, OSError):
                self.send(404, {'error': 'Completed atlas not found.'})
        else:
            routes = {'/': ('index.html', 'text/html; charset=utf-8'),
                      '/app.js': ('app.js', 'application/javascript'), '/styles.css': ('styles.css', 'text/css')}
            if path not in routes:
                self.send(404, {'error': 'Not found.'})
                return
            name, content_type = routes[path]
            try:
                self.send(200, (self.server.root / 'web' / name).read_bytes(), content_type)
            except OSError:
                self.send(404, {'error': 'Interface file not found.'})

    def do_POST(self):
        if not self.allowed():
            return
        try:
            if self.headers.get('Content-Type', '').split(';')[0].strip() != 'application/json':
                self.send(415, {'error': 'Content-Type must be application/json.'})
                return
            length = int(self.headers.get('Content-Length', '-1'))
            if not 0 <= length <= MAX_REQUEST or self.headers.get('Transfer-Encoding'):
                self.send(413, {'error': 'Request body is missing or too large.'})
                return
            payload = json.loads(self.rfile.read(length))
            path = urlsplit(self.path).path
            if path == '/api/material-presets':
                self.send(200, self.server.material_presets.save(payload))
            elif path == '/api/jobs':
                self.send(202, self.server.submit(payload))
            elif path == '/api/bulk-runs':
                self.send(202, self.server.submit_bulk(payload))
            elif re.fullmatch(r'/api/bulk-runs/[a-f0-9]{32}/cancel', path):
                if payload != {}:
                    raise ValueError('Cancellation expects an empty object.')
                self.send(200, self.server.cancel_bulk(path.split('/')[3]))
            elif re.fullmatch(r'/api/jobs/[a-f0-9]{32}/cancel', path):
                if payload != {}:
                    raise ValueError('Cancellation expects an empty object.')
                self.send(200, self.server.cancel(path.split('/')[3]))
            else:
                self.send(404, {'error': 'Not found.'})
        except KeyError:
            self.send(404, {'error': 'Batch, bulk run, material preset, or revision not found.'})
        except (ValueError, TypeError, UnicodeDecodeError) as error:
            self.send(400, {'error': str(error)})
        except RuntimeError as error:
            self.send(409, {'error': str(error)})


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--port', type=int, default=8770)
    parser.add_argument('--blender', help='Path to Blender; otherwise use ASTEROID_BLENDER or auto-detect.')
    parser.add_argument('--no-open', action='store_true')
    args = parser.parse_args()
    server = BatchServer(('127.0.0.1', args.port), blender=args.blender)
    url = f'http://127.0.0.1:{server.server_port}'
    print(f'Asteroid Atlas Workshop: {url}', flush=True)
    if not args.no_open:
        webbrowser.open(url)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.close_jobs()
        server.server_close()


if __name__ == '__main__':
    main()
