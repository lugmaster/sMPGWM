"""Capture one celestial preview using the installed Godot renderer."""

import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import threading
import time

from PIL import Image

from .canonical_star import source_files, copy_sources

GPU_LOCK = threading.Lock()
ADAPTER = Path(__file__).parent / 'godot_adapter'


def encoded(value):
    return json.dumps(value, sort_keys=True, separators=(',', ':'), allow_nan=False).encode()


def digest(value):
    return hashlib.sha256(value).hexdigest()


def subprocess_options():
    if os.name != 'nt':
        return {}
    startup = subprocess.STARTUPINFO()
    startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
    startup.wShowWindow = subprocess.SW_HIDE
    return {'startupinfo': startup, 'creationflags': subprocess.CREATE_NO_WINDOW}


def prepare(root, config):
    source = Path(config['source_project']).resolve()
    engine = Path(config['godot_executable']).resolve()
    if not engine.is_file() or not (source / 'Planets/Planet.gd').is_file():
        raise ValueError('Configure source_project and godot_executable in rendering.json to generate previews.')
    fingerprint = {name: digest(content) for name, content in source_files(source)}
    fingerprint['license'] = digest((source / 'LICENSE').read_bytes())
    for name in ('render_sprites.gd', 'project.godot'):
        fingerprint[name] = digest((ADAPTER / name).read_bytes())
    fingerprint['engine'] = subprocess.check_output(
        [str(engine), '--version'], text=True, timeout=30, **subprocess_options()).strip()
    identity = digest(encoded(fingerprint))
    destination = root / 'workspace/renderer' / identity
    if not (destination / 'ready.json').is_file():
        destination.mkdir(parents=True, exist_ok=True)
        copy_sources(source, destination)
        shutil.copyfile(source / 'LICENSE', destination / 'LICENSE.PixelPlanets')
        for name in ('render_sprites.gd', 'project.godot'):
            shutil.copyfile(ADAPTER / name, destination / name)
        (destination / 'ready.json').write_bytes(encoded(fingerprint))
    return destination, engine, identity


def capture(root, config, celestial, destination, cancel):
    while not GPU_LOCK.acquire(timeout=0.1):
        if cancel.is_set():
            raise InterruptedError('Preview cancelled.')
    try:
        if cancel.is_set():
            raise InterruptedError('Preview cancelled.')
        renderer, engine, renderer_id = prepare(root, config)
        recipe = {key: celestial[key] for key in ('layers', 'dither', 'palette_groups', 'colors')}
        recipe.update(id='preview', scene=celestial['scene'].replace(
            'res://assets/world/celestial/PixelPlanets/', 'res://', 1),
            render_px=celestial['source_resolution'], seed=1, phase=0,
            rotation_radians=0, light_origin=[1.0, 0.5])
        cache_key = digest(encoded([renderer_id, recipe, config['rendering_method'], config['rendering_driver']]))
        cache = root / 'cache' / (cache_key + '.png')
        if cache.is_file():
            try:
                with Image.open(cache) as image:
                    image.verify()
                if cancel.is_set():
                    raise InterruptedError('Preview cancelled.')
                shutil.copyfile(cache, destination / 'preview.png')
                return
            except InterruptedError:
                raise
            except (OSError, ValueError):
                cache.unlink(missing_ok=True)
        request = destination / 'request.json'
        request.write_bytes(encoded([recipe]))
        output = destination / 'capture'
        output.mkdir()
        command = [str(engine), '--path', str(renderer), '--audio-driver', 'Dummy',
                   '--rendering-method', config['rendering_method'], '--rendering-driver', config['rendering_driver'],
                   '--resolution', '64x64', '--position', '-32000,-32000', '--disable-vsync',
                   '--script', 'res://render_sprites.gd', '--', str(request), str(output)]
        started = time.monotonic()
        log_path = destination / 'renderer.log'
        with log_path.open('w', encoding='utf-8') as log:
            process = subprocess.Popen(command, cwd=renderer, stdout=log, stderr=subprocess.STDOUT,
                                       **subprocess_options())
            try:
                while process.poll() is None:
                    if cancel.wait(0.1):
                        raise InterruptedError('Preview cancelled.')
                    text = log_path.read_text(encoding='utf-8', errors='replace')
                    if 'SCRIPT ERROR:' in text or 'SHADER ERROR:' in text:
                        raise RuntimeError('Celestial preview failed: ' + text[-2000:])
                    if time.monotonic() - started > config['timeout_seconds']:
                        raise TimeoutError('Celestial preview timed out; inspect workspace/previews for the renderer log.')
            finally:
                if process.poll() is None:
                    process.terminate()
                    try:
                        process.wait(timeout=5)
                    except subprocess.TimeoutExpired:
                        process.kill()
                        process.wait()
        text = log_path.read_text(encoding='utf-8', errors='replace')
        if process.returncode or 'SCRIPT ERROR:' in text or 'SHADER ERROR:' in text:
            raise RuntimeError('Celestial preview failed: ' + text[-2000:])
        if cancel.is_set():
            raise InterruptedError('Preview cancelled.')
        with Image.open(output / 'preview.png') as image:
            if image.mode != 'RGBA' or image.size != (celestial['source_resolution'],) * 2:
                raise ValueError('Renderer returned unexpected image dimensions or format.')
            image.thumbnail((768, 768), Image.Resampling.LANCZOS)
            image.save(destination / 'preview.png')
        cache.parent.mkdir(exist_ok=True)
        shutil.copyfile(destination / 'preview.png', cache)
    finally:
        GPU_LOCK.release()
