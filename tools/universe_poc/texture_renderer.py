"""Render the selected PixelPlanets recipes as cached transparent previews."""

import hashlib
import json
import math
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import threading

from PIL import Image
from orb_selection import VARIANT_COUNT

GPU_LOCK = threading.Lock()
PREVIEW_PIXELS = 256
LIGHTING_PATCH_VERSION = 'full-light-v1'
_PREPARED = {}


def _encode(value):
    return json.dumps(value, sort_keys=True, separators=(',', ':'), allow_nan=False).encode()


def _digest(data):
    return hashlib.sha256(data).hexdigest()


def _subprocess_options():
    if os.name != 'nt':
        return {}
    startup = subprocess.STARTUPINFO()
    startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
    startup.wShowWindow = subprocess.SW_HIDE
    return {'startupinfo': startup, 'creationflags': subprocess.CREATE_NO_WINDOW}


def _patch_shader_lighting(source):
    if 'light_origin' not in source:
        return source
    source = source.replace('shader_type canvas_item;',
                            'shader_type canvas_item;\nuniform bool smpgwm_full_light = false;', 1)
    return re.sub(r'float (d_light|light_d)\s*=\s*([^;]+);',
                  r'float \1 = smpgwm_full_light ? 0.0 : (\2);', source)


def _prepare(root):
    settings = json.loads((root / 'rendering.json').read_bytes())
    source = Path(settings['source_project']).resolve()
    engine = Path(settings['godot_executable']).resolve()
    if not engine.is_file() or not (source / 'Planets/Planet.gd').is_file():
        raise ValueError('Set valid PixelPlanets and Godot paths in rendering.json')
    sources = {path.relative_to(source).as_posix(): _digest(path.read_bytes())
               for path in sorted((source / 'Planets').rglob('*')) if path.is_file()}
    sources['LICENSE'] = _digest((source / 'LICENSE').read_bytes())
    upstream = _digest(_encode(sources))
    adapter_files = ('project.godot', 'render_sprites.gd')
    adapter = {name: _digest((root / 'godot_adapter' / name).read_bytes()) for name in adapter_files}
    adapter['lighting_patch'] = LIGHTING_PATCH_VERSION
    cache_key = (str(root), str(engine), engine.stat().st_mtime_ns, upstream, _digest(_encode(adapter)))
    if cache_key in _PREPARED:
        metadata, destination = _PREPARED[cache_key]
        return settings, metadata, destination, engine
    version = subprocess.check_output([str(engine), '--version'], text=True, timeout=30,
                                      **_subprocess_options()).strip()
    metadata = {'engine_version': version, 'upstream_fingerprint': upstream,
                'adapter_fingerprint': _digest(_encode(adapter))}
    fingerprint = _digest(_encode(metadata))
    destination = root / 'workspace/texture_renderer' / fingerprint
    if not (destination / 'ready.json').is_file():
        destination.mkdir(parents=True, exist_ok=True)
        shutil.copytree(source / 'Planets', destination / 'Planets', dirs_exist_ok=True)
        for shader in (destination / 'Planets').rglob('*.gdshader'):
            shader.write_text(_patch_shader_lighting(shader.read_text(encoding='utf-8')), encoding='utf-8')
        shutil.copy2(source / 'LICENSE', destination / 'LICENSE.PixelPlanets')
        for name in adapter_files:
            shutil.copy2(root / 'godot_adapter' / name, destination / name)
        (destination / 'ready.json').write_bytes(_encode(metadata))
    _PREPARED[cache_key] = metadata, destination
    return settings, metadata, destination, engine


def texture_definition(orb, color, body, metadata, settings, frame=0):
    if orb['color_preset_id'] != color['color_preset_id'] or body['color_preset_id'] != orb['color_preset_id']:
        raise ValueError('Texture must use the saved preset color scheme')
    if type(frame) is not int or not 0 <= frame < VARIANT_COUNT:
        raise ValueError('Appearance variant must be in 0..8')
    rotation, light = body['rotation_radians'], body['light_origin']
    if type(rotation) not in (int, float) or not math.isfinite(rotation):
        raise ValueError('Body rotation must be finite')
    if (not isinstance(light, list) or len(light) != 2
            or any(type(value) not in (int, float) or not math.isfinite(value) for value in light)):
        raise ValueError('Body lighting requires two finite coordinates')
    if type(body['full_light']) is not bool or type(body['surface_seed']) is not int:
        raise ValueError('Invalid body lighting or surface seed')
    if orb['provenance']['upstream_fingerprint'] != metadata['upstream_fingerprint']:
        raise ValueError('PixelPlanets source differs from the saved preset; restore the matching source')
    construction = orb['construction']
    if construction['source_resolution'] != 4096:
        raise ValueError('Preset shader source resolution must be 4096')
    scene = construction['scene']
    if not scene.startswith('res://Planets/') or '..' in scene or not scene.endswith('.tscn'):
        raise ValueError('Preset scene must be inside PixelPlanets/Planets')
    recipe = {key: construction[key] for key in
              ('scene', 'layers', 'dither', 'palette_groups')}
    recipe.update(colors=color['rgba'], seed=body['surface_seed'], phase=frame / VARIANT_COUNT,
                  rotation_radians=rotation, light_origin=light, full_light=body['full_light'])
    return {'recipe': recipe, 'frame_index': frame, 'shader_pixels': 4096, 'capture_pixels': 512,
            'output_pixels': PREVIEW_PIXELS, 'renderer': metadata,
            'rendering_method': settings['rendering_method'], 'rendering_driver': settings['rendering_driver']}


def texture_path(root, identity):
    if not isinstance(identity, str) or not re.fullmatch('[a-f0-9]{64}', identity):
        raise ValueError('Invalid texture identity')
    root = Path(root).resolve()
    folder = root / 'cache/planet_textures' / identity
    image = folder / 'image.png'
    if folder.resolve() != folder or image.resolve() != image:
        raise ValueError('Texture cache cannot contain symbolic links')
    manifest = json.loads((folder / 'manifest.json').read_bytes())
    if (_digest(_encode(manifest['definition'])) != identity
            or _digest(image.read_bytes()) != manifest['sha256']
            or _digest((folder / 'LICENSE.PixelPlanets').read_bytes()) != manifest['license_sha256']):
        raise ValueError('Texture cache checksum mismatch')
    return image


def prepare_textures(root, universe):
    """Resolve nine sun-oriented variants, selecting one fixed texture per body."""
    root = Path(root).resolve()
    with GPU_LOCK:
        settings, metadata, renderer, engine = _prepare(root)
        collection = universe['collection']
        presets = {orb['orb_preset_id']: orb for orb in collection['orb_presets']}
        definitions, result = {}, {}
        for body in universe['bodies']:
            selected_frame = body['frame_index']
            if type(selected_frame) is not int or not 0 <= selected_frame < VARIANT_COUNT:
                raise ValueError('Selected appearance variant must be in 0..8')
            orb = presets[body['preset']]
            color = collection['colors'][orb['color_preset_id']]
            frames = []
            for frame in range(VARIANT_COUNT):
                definition = texture_definition(orb, color, body, metadata, settings, frame)
                identity = _digest(_encode(definition))
                frames.append(identity)
                if identity in result or identity in definitions:
                    continue
                try:
                    result[identity] = texture_path(root, identity)
                except (OSError, ValueError, KeyError):
                    definitions[identity] = definition
            body['textures'] = frames
            body['texture'] = frames[selected_frame]
        if not definitions:
            return result

        cache = root / 'cache/planet_textures'
        cache.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(prefix='.render-', dir=cache) as temporary:
            batch = Path(temporary)
            requests = [{**definition['recipe'], 'id': identity, 'render_px': PREVIEW_PIXELS}
                        for identity, definition in definitions.items()]
            request_path = batch / 'requests.json'
            request_path.write_bytes(_encode(requests))
            output = batch / 'images'
            log_path = root / 'diagnostics/texture_renderer.log'
            log_path.parent.mkdir(parents=True, exist_ok=True)
            command = [str(engine), '--path', str(renderer), '--audio-driver', 'Dummy',
                       '--rendering-method', settings['rendering_method'],
                       '--rendering-driver', settings['rendering_driver'],
                       '--resolution', '64x64', '--position', '-32000,-32000', '--disable-vsync',
                       '--script', 'res://render_sprites.gd', '--', str(request_path), str(output)]
            with log_path.open('w', encoding='utf-8') as logfile:
                try:
                    process = subprocess.run(command, cwd=renderer, stdout=logfile, stderr=subprocess.STDOUT,
                                             timeout=settings.get('timeout_seconds', 180), **_subprocess_options())
                except subprocess.TimeoutExpired as error:
                    raise TimeoutError('Planet texture rendering timed out; see diagnostics/texture_renderer.log') from error
            log = log_path.read_text(encoding='utf-8', errors='replace')
            if process.returncode or 'SCRIPT ERROR:' in log or 'SHADER ERROR:' in log:
                raise RuntimeError('Planet texture rendering failed: ' + log[-2500:])
            license_path = renderer / 'LICENSE.PixelPlanets'
            for identity, definition in definitions.items():
                source = output / (identity + '.png')
                with Image.open(source) as image:
                    if image.size != (PREVIEW_PIXELS, PREVIEW_PIXELS) or image.mode != 'RGBA':
                        raise ValueError('Renderer must return a transparent 256px RGBA preview')
                    image.verify()
                folder = cache / identity
                folder.mkdir(exist_ok=True)
                source.replace(folder / 'image.png')
                shutil.copy2(license_path, folder / 'LICENSE.PixelPlanets')
                manifest = {'definition': definition, 'sha256': _digest((folder / 'image.png').read_bytes()),
                            'license_sha256': _digest(license_path.read_bytes())}
                (folder / 'manifest.json').write_bytes(_encode(manifest))
                result[identity] = texture_path(root, identity)
        return result
