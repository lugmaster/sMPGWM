"""Cancellable single-celestial preview jobs; saved catalogues contain no render history."""

from copy import deepcopy
import json
from pathlib import Path
import re
import threading
import uuid

from rendering.capture import capture
from rendering.catalogue import read_types


class PreviewService:
    def __init__(self, root):
        self.root = Path(root).resolve()
        self.config = json.loads((self.root / 'rendering.json').read_text(encoding='utf-8'))
        self._jobs = {}
        self._lock = threading.Lock()
        self._closed = False

    def types(self):
        types = read_types(Path(self.config['source_project']))
        for entry in types:
            entry['scene'] = entry['scene'].replace('res://', 'res://assets/world/celestial/PixelPlanets/', 1)
        return types

    def start(self, celestial):
        from definition_store import validate_celestial
        validate_celestial(celestial)
        celestial = deepcopy(celestial)
        identity = uuid.uuid4().hex
        directory = self.root / 'workspace/previews' / identity
        if directory.resolve() != directory:
            raise ValueError('Preview workspace must not contain symbolic links.')
        cancel = threading.Event()
        result = {'id': identity, 'status': 'queued'}

        def run():
            try:
                with self._lock:
                    result['status'] = 'running'
                capture(self.root, self.config, celestial, directory, cancel)
                with self._lock:
                    result['status'] = 'cancelled' if cancel.is_set() else 'complete'
                    if not cancel.is_set():
                        result['image'] = '/previews/' + identity + '.png'
            except InterruptedError:
                with self._lock:
                    result['status'] = 'cancelled'
            except Exception as error:
                with self._lock:
                    result.update(status='failed', error=str(error))

        worker = threading.Thread(target=run, name='celestial-preview-' + identity)
        with self._lock:
            if self._closed:
                raise RuntimeError('Preview service is closed.')
            directory.mkdir(parents=True)
            self._jobs[identity] = (result, cancel, worker, directory)
            worker.start()
            return dict(result)

    def _job(self, identity):
        if not isinstance(identity, str) or not re.fullmatch('[a-f0-9]{32}', identity) or identity not in self._jobs:
            raise FileNotFoundError('Unknown preview.')
        return self._jobs[identity]

    def status(self, identity):
        with self._lock:
            return dict(self._job(identity)[0])

    def cancel(self, identity):
        with self._lock:
            result, cancel, _, _ = self._job(identity)
            cancel.set()
            return dict(result)

    def asset(self, identity):
        with self._lock:
            result, _, _, directory = self._job(identity)
            if result['status'] != 'complete':
                raise FileNotFoundError('Preview image is not ready.')
            return directory / 'preview.png'

    def close(self):
        with self._lock:
            self._closed = True
            jobs = list(self._jobs.values())
            for _, cancel, _, _ in jobs:
                cancel.set()
        for _, _, worker, _ in jobs:
            worker.join()
