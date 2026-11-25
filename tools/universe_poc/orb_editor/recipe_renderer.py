"""Resolve shared world surfaces and prepare verified originals and derivatives."""

import json
from pathlib import Path
import shutil
import tempfile
import uuid

from PIL import Image, __version__ as pillow_version

from .collection_renderer import capture, prepare
from .orb_model import surface_seed
from .preset_store import digest, encode

from texture_renderer import GPU_LOCK
RESIZE_VERSION = 'pillow-lanczos-rgba-v1/' + pillow_version


def local_path(root, relative):
    root = Path(root).resolve()
    path = root / relative
    if path.resolve() != path or not path.is_relative_to(root):
        raise ValueError('Generated data directories cannot contain symbolic links')
    return path


def check_cancel(cancel):
    if cancel is not None and cancel.is_set():
        raise InterruptedError('Universe generation cancelled')


def resolve_recipe(orb, color, world_seed):
    construction = orb['construction']
    recipe = {key: construction[key] for key in ('scene', 'layers', 'dither', 'palette_groups')}
    recipe.update(colors=color['rgba'], seed=surface_seed(1, orb), rotation_radians=0, light_origin=[1, 0.5])
    return recipe


def source_identity(orb, color, world_seed, frame_index, defaults):
    if frame_index != 0:
        raise ValueError('Preset previews contain one image')
    recipe = resolve_recipe(orb, color, world_seed)
    generation = defaults.get('generation', {})
    definition = {'recipe': recipe, 'frame_index': frame_index, 'phase': frame_index / 9,
                  'source_resolution': 4096, 'provenance': orb['provenance'],
                  'rendering_method': generation.get('rendering_method', 'gl_compatibility'),
                  'rendering_driver': generation.get('rendering_driver', 'opengl3')}
    return digest(encode(definition)), definition


def verified_image(folder, pixels, identity):
    for name in ('manifest.json', 'image.png', 'LICENSE.PixelPlanets'):
        path = folder / name
        if path.resolve() != path:
            raise RuntimeError('Cache files cannot be symbolic links')
    manifest = json.loads((folder / 'manifest.json').read_bytes())
    source = folder / 'image.png'
    if manifest['id'] != identity or digest(source.read_bytes()) != manifest['sha256']:
        raise ValueError('Altered image cache')
    if 'definition' in manifest:
        if digest(encode(manifest['definition'])) != identity:
            raise ValueError('Altered source cache recipe')
        if digest((folder / 'LICENSE.PixelPlanets').read_bytes()) != manifest['license_sha256']:
            raise ValueError('Missing or altered source attribution')
    with Image.open(source) as image:
        if image.size != (pixels, pixels) or image.mode != 'RGBA' or image.format != 'PNG':
            raise ValueError('Invalid cached image dimensions or format')
        image.verify()
    return manifest


def ensure_sources_available(root, defaults, selections, world_seed, cancel):
    missing = []
    for orb, color, frame_index in selections:
        check_cancel(cancel)
        identity, _ = source_identity(orb, color, world_seed, frame_index, defaults)
        cache = local_path(root, 'cache/orb_sources/' + identity)
        try:
            verified_image(cache, 4096, identity)
        except (OSError, ValueError, KeyError):
            missing.append(orb)
    if missing:
        metadata, _, _ = prepare(Path(root), defaults)
        for orb in missing:
            for key in ('upstream_fingerprint', 'adapter_fingerprint', 'engine_version', 'renderer_fingerprint'):
                if orb['provenance'].get(key) != metadata[key]:
                    raise ValueError(f'Renderer dependency {key} differs from the saved orb; review and save the collection with the installed renderer')


def prepare_source(root, defaults, orb, color, world_seed, frame_index, cancel):
    check_cancel(cancel)
    identity, definition = source_identity(orb, color, world_seed, frame_index, defaults)
    cache = local_path(root, 'cache/orb_sources/' + identity)
    try:
        manifest = verified_image(cache, 4096, identity)
        return cache / 'image.png', manifest, True
    except (OSError, ValueError, KeyError):
        pass
    while not GPU_LOCK.acquire(timeout=0.2):
        check_cancel(cancel)
    try:
        check_cancel(cancel)
        try:
            manifest = verified_image(cache, 4096, identity)
            return cache / 'image.png', manifest, True
        except (OSError, ValueError, KeyError):
            pass
        metadata, renderer, _ = prepare(Path(root), defaults)
        for key in ('upstream_fingerprint', 'adapter_fingerprint', 'engine_version', 'renderer_fingerprint'):
            if orb['provenance'].get(key) != metadata[key]:
                raise ValueError(f'Renderer dependency {key} differs from the saved orb; save a reviewed collection revision with the installed renderer')
        cache.parent.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(prefix='.source-', dir=cache.parent) as temporary:
            batch = Path(temporary)
            job_id = uuid.uuid4().hex
            _, frames = capture(Path(root), defaults, batch, definition['recipe'],
                                {'id': job_id}, cancel, frame_indices=[frame_index])
            frame = batch / f'frame_{frame_index + 1:02d}'
            manifest = {'id': identity, 'sha256': frames[0]['sha256'], 'definition': definition,
                        'renderer': metadata, 'license_sha256': digest((renderer / 'LICENSE.PixelPlanets').read_bytes())}
            render_manifest = batch / 'capture/render_manifest.json'
            if render_manifest.exists():
                manifest['render_details'] = json.loads(render_manifest.read_bytes())
            logfile = Path(root) / 'diagnostics/collection_jobs' / job_id / 'renderer.log'
            if logfile.exists():
                manifest['renderer_environment'] = [line for line in logfile.read_text(encoding='utf-8', errors='replace').splitlines()
                                                    if any(word in line for word in ('OpenGL', 'Vulkan', 'Adapter', 'Driver', 'GPU'))]
            elif frames[0].get('renderer_environment'):
                manifest['renderer_environment'] = frames[0]['renderer_environment']
            check_cancel(cancel)
            cache.mkdir(exist_ok=True)
            shutil.copy2(frame / 'source.png', cache / 'image.png')
            shutil.copy2(renderer / 'LICENSE.PixelPlanets', cache / 'LICENSE.PixelPlanets')
            (cache / 'manifest.json').write_bytes(encode(manifest))
        verified_image(cache, 4096, identity)
        return cache / 'image.png', manifest, False
    finally:
        GPU_LOCK.release()


def prepare_derivative(root, source, source_manifest, pixels, cancel):
    check_cancel(cancel)
    identity = digest(encode([source_manifest['id'], source_manifest['sha256'], pixels, RESIZE_VERSION]))
    cache = local_path(root, 'cache/orb_derivatives/' + identity)
    try:
        return cache / 'image.png', verified_image(cache, pixels, identity), True
    except (OSError, ValueError, KeyError):
        pass
    cache.mkdir(parents=True, exist_ok=True)
    temporary = cache / (uuid.uuid4().hex + '.png')
    try:
        with Image.open(source) as original:
            with original.resize((pixels, pixels), Image.Resampling.LANCZOS) as image:
                image.save(temporary)
        check_cancel(cancel)
        manifest = {'id': identity, 'source_id': source_manifest['id'], 'pixels': pixels,
                    'resize_version': RESIZE_VERSION, 'sha256': digest(temporary.read_bytes())}
        temporary.replace(cache / 'image.png')
        (cache / 'manifest.json').write_bytes(encode(manifest))
        return cache / 'image.png', manifest, False
    finally:
        temporary.unlink(missing_ok=True)


def preview(root, defaults, orb, color, world_seed, batch_directory, job, cancel):
    frames = []
    for index in range(1):
        source, manifest, _ = prepare_source(root, defaults, orb, color, world_seed, index, cancel)
        destination = Path(batch_directory) / f'frame_{index + 1:02d}'
        destination.mkdir(parents=True, exist_ok=True)
        shutil.copy2(source, destination / 'source.png')
        with Image.open(source) as image:
            image.thumbnail((192, 192), Image.Resampling.LANCZOS)
            image.save(destination / 'thumbnail.png')
        frames.append({'frame_number': index + 1, 'phase': index / 9, 'sha256': manifest['sha256']})
        job['completed'] = index + 1
    return resolve_recipe(orb, color, world_seed), frames
