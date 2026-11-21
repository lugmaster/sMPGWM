"""Generate worlds from two independent, pinned recipe-library revisions."""

import argparse
import copy
from datetime import datetime, timezone
import json
import math
import os
from pathlib import Path
import shutil
import tempfile
import threading
import time
import uuid

from collection_catalogue import read_types
from collection_metrics import peak_memory_bytes
from generate import contact_sheet, derived_seed, image_dependencies, overview, texture_pixels, validate_config
from layout import generate_layout, iter_bodies
from map_render import render_map
from orb_model import coverage, select_system, SEED_POLICY, SELECTION_POLICY, TUPLE_SELECTION_POLICY, validate_collection
from preset_store import digest, encode
from recipe_renderer import (check_cancel, prepare_derivative, prepare_source, source_identity,
                             ensure_sources_available, local_path, RESIZE_VERSION)
from recipe_store import RecipeStore

ROOT = Path(__file__).resolve().parent


def implementation_version():
    files = ('recipe_generate.py', 'recipe_renderer.py', 'orb_model.py', 'layout.py', 'map_render.py',
             'generate.py', 'collection_catalogue.py', 'collection_renderer.py')
    return 'recipes-2-' + digest(encode({name: digest((ROOT / name).read_bytes()) for name in files}))[:16]


def load_pinned(store, identity, revision):
    if revision is None:
        revision = json.loads(store.path(identity, 'preset.json').read_bytes())['current_revision']
    return revision, store.load(identity, revision)


def verify_export(destination, inputs):
    manifest = json.loads((destination / 'manifest.json').read_bytes())
    if manifest.get('status') != 'complete' or manifest.get('inputs') != inputs:
        raise ValueError('Export identity collision or incomplete export')
    for relative, checksum in manifest['outputs'].items():
        path = (destination / relative).resolve()
        if not path.is_relative_to(destination.resolve()) or digest(path.read_bytes()) != checksum:
            raise ValueError('Altered completed export: ' + relative)
    required = {'inputs.json', 'recipes.json', 'overview.png', 'orb_catalogue.png', 'LICENSE.PixelPlanets'}
    for index in range(inputs['layout_count']):
        for name in ('layout.json', 'map.png', 'screen.png'):
            required.add(f'layouts/layout_{index + 1:02d}/{name}')
    if not required.issubset(manifest['outputs']):
        raise ValueError('Incomplete export output manifest')
    return manifest


def generate_recipe_universe(root, collection_id, collection_revision, universe_id, universe_revision,
                             seed, progress=None, cancel=None):
    root = Path(root).resolve()
    report = progress or (lambda message: None)
    cancel = cancel or threading.Event()
    check_cancel(cancel)
    report('Validation: pinning collection and universe revisions')
    collections = RecipeStore(root / 'orb_collections', 'orb_collection', lambda content: None)
    universes = RecipeStore(root / 'universe_presets', 'universe_preset', lambda content: None)
    collection_revision, collection = load_pinned(collections, collection_id, collection_revision)
    universe_revision, universe = load_pinned(universes, universe_id, universe_revision)
    defaults = json.loads((root / 'config.json').read_text(encoding='utf-8-sig'))
    config = copy.deepcopy(defaults)
    allowed = {'layout_count', 'preview', 'universe', 'size_sets'}
    if set(universe['content']) != allowed:
        raise ValueError('Universe presets contain only layout_count, preview, universe and size_sets')
    config.update(copy.deepcopy(universe['content']))
    config['seed'] = seed
    validate_config(config)
    content = collection['content']
    member_revisions = {pin['orb_preset_id']: pin['revision'] for pin in content.get('member_pins', [])}
    # The bundled schema remains available when only exact image caches are installed.
    catalogue_file = ROOT / 'collection_types.json'
    if (Path(defaults.get('source_project', '')) / 'Planets/Planet.gd').is_file():
        types = read_types(defaults['source_project'])
    elif catalogue_file.exists():
        types = json.loads(catalogue_file.read_bytes())
    else:
        types = read_types(defaults['source_project'])
    catalogue = types if isinstance(types, dict) else {item['id']: item for item in types}
    validate_collection(content, catalogue, allow_incomplete=False)
    readiness = coverage(content, catalogue)
    if not readiness['ready']:
        raise ValueError('Orb collection is not ready: ' + json.dumps(readiness))
    inputs = {'format_version': 2, 'collection_id': collection_id, 'collection_revision': collection_revision,
              'collection_name': collection['name'], 'universe_id': universe_id,
              'universe_revision': universe_revision, 'universe_name': universe['name'],
              'seed': seed, 'layout_count': config['layout_count'], 'seed_policy': SEED_POLICY,
              'selection_policy': SELECTION_POLICY,
              'tuple_selection_policy': TUPLE_SELECTION_POLICY,
              'generator_version': implementation_version(), 'dependencies': image_dependencies(),
              'resize_version': RESIZE_VERSION,
              'rendering_method': defaults.get('generation', {}).get('rendering_method', 'gl_compatibility'),
              'rendering_driver': defaults.get('generation', {}).get('rendering_driver', 'opengl3')}
    full_hash = digest(encode(inputs))
    destination = local_path(root, 'exports/' + full_hash[:16])
    relative = destination.relative_to(root).as_posix()
    if destination.exists():
        manifest = verify_export(destination, inputs)
        report('Reused verified completed export')
        return {'export_relative_path': relative, 'manifest': manifest}
    destination.parent.mkdir(parents=True, exist_ok=True)
    staging = Path(tempfile.mkdtemp(prefix='.staging-', dir=destination.parent))
    diagnostics = local_path(root, 'diagnostics/universe_jobs/' + uuid.uuid4().hex)
    diagnostics.mkdir(parents=True)
    started = time.monotonic()
    timings = {'gpu_captures': 0, 'source_cache_hits': 0, 'derivative_cache_hits': 0, 'placement_restarts': []}
    try:
        (staging / 'inputs.json').write_bytes(encode(inputs))
        layouts, sources, chosen = [], {}, {}
        tuple_usage = {}
        stage = time.monotonic()
        for index in range(config['layout_count']):
            check_cancel(cancel)
            report(f'Layout and selection: {index + 1}/{config["layout_count"]}')
            layout = generate_layout(config, derived_seed(seed, 'layout', index))
            timings['placement_restarts'].append(layout['placement_restarts'])
            for system in sorted(layout['systems'], key=lambda item: item['id']):
                for body, orb, item, resolved_seed in select_system(content['orb_presets'], system, seed, index, tuple_usage):
                    color = content['colors'][item['color_preset_id']]
                    source_id, _ = source_identity(orb, color, seed, item['frame_index'], defaults)
                    sources[source_id] = (orb, color, item['frame_index'])
                    chosen[orb['orb_preset_id']] = orb
                    body.update(orb_preset_id=orb['orb_preset_id'], orb_preset_revision=orb.get('revision', digest(encode(orb))),
                                orb_library_revision=member_revisions.get(orb['orb_preset_id']),
                                orb_preset_name=orb['name'], color_preset_id=item['color_preset_id'],
                                tuple_id=digest(encode([item['frame_index'], item['color_preset_id']])),
                                frame_index=item['frame_index'], frame_number=item['frame_index'] + 1,
                                phase=item['frame_index'] / 9, resolved_surface_seed=resolved_seed,
                                source_id=source_id, type=orb['scene_type'], sprite_name=orb['name'])
                    if body['kind'] != 'sun':
                        light = orb['construction']['light_origin']
                        captured_angle = math.degrees(math.atan2(light[1] - 0.5, light[0] - 0.5))
                        body['rotation_degrees'] = round((body['rotation_degrees'] - captured_angle) % 360, 6)
            layouts.append(layout)
        timings['layout_seconds'] = time.monotonic() - stage
        report('Validation: checking selected source caches and renderer dependencies')
        ensure_sources_available(root, defaults, sources.values(), seed, cancel)
        colors = {}
        for orb in chosen.values():
            for item in orb['tuples']:
                colors[item['color_preset_id']] = content['colors'][item['color_preset_id']]
        (staging / 'recipes.json').write_bytes(encode({
            'orb_presets': [chosen[key] for key in sorted(chosen)], 'colors': colors,
            'member_pins': [pin for pin in content.get('member_pins', []) if pin['orb_preset_id'] in chosen]}))
        assets = staging / 'assets'
        assets.mkdir()
        prepared = {}
        stage = time.monotonic()
        for index, source_id in enumerate(sorted(sources)):
            check_cancel(cancel)
            report(f'Source preparation: {index + 1}/{len(sources)}')
            orb, color, frame = sources[source_id]
            source, metadata, hit = prepare_source(root, defaults, orb, color, seed, frame, cancel)
            prepared[source_id] = (source, metadata)
            timings['source_cache_hits' if hit else 'gpu_captures'] += 1
            shutil.copy2(source, assets / (source_id + '-source.png'))
            (assets / (source_id + '-source.json')).write_bytes(encode(metadata))
            license_path = source.parent / 'LICENSE.PixelPlanets'
            if license_path.exists():
                shutil.copy2(license_path, staging / 'LICENSE.PixelPlanets')
        timings['preparation_seconds'] = time.monotonic() - stage
        report('Derivatives: preparing selected body dimensions')
        stage = time.monotonic()
        entries, derivatives = {}, {}
        for layout in layouts:
            for system in layout['systems']:
                for body in iter_bodies(system):
                    check_cancel(cancel)
                    pixels = texture_pixels(config, body['diameter_world'])
                    key = (body['source_id'], pixels)
                    source, source_metadata = prepared[body['source_id']]
                    if key not in derivatives:
                        sprite, metadata, hit = prepare_derivative(root, source, source_metadata, pixels, cancel)
                        derivatives[key] = metadata
                        timings['derivative_cache_hits'] += int(hit)
                        shutil.copy2(sprite, assets / (metadata['id'] + '.png'))
                    metadata = derivatives[key]
                    identity = metadata['id']
                    body.update(sprite_id=identity, asset_id=identity, asset_sha256=metadata['sha256'],
                                source_sha256=source_metadata['sha256'])
                    path = 'assets/' + identity + '.png'
                    entries[identity] = {'id': identity, 'path': path, 'thumbnail': path,
                                         'display_name': body['orb_preset_name'], 'role': body['kind'] + 's',
                                         'size_category': body['size_set']}
        timings['derivative_seconds'] = time.monotonic() - stage
        screens = []
        stage = time.monotonic()
        requests = [entries[key] for key in sorted(entries)]
        for index, layout in enumerate(layouts):
            check_cancel(cancel)
            report(f'Map export: {index + 1}/{len(layouts)}')
            folder = staging / 'layouts' / f'layout_{index + 1:02d}'
            folder.mkdir(parents=True)
            (folder / 'layout.json').write_bytes(encode(layout))
            render_map(layout, requests, staging, config, folder / 'map.png')
            check_cancel(cancel)
            render_map(layout, requests, staging, config, folder / 'screen.png', target_width=1920)
            screens.append(folder / 'screen.png')
        timings['map_seconds'] = time.monotonic() - stage
        contact_sheet(requests, staging, staging / 'orb_catalogue.png', title='Orb presets / PixelPlanets (Deep-Fold, MIT)')
        overview(screens, staging / 'overview.png', config)
        check_cancel(cancel)
        manifest = {**inputs, 'inputs': inputs, 'run_sha256': full_hash, 'status': 'complete',
                    'completed_at': datetime.now(timezone.utc).isoformat(),
                    'layout_seeds': [layout['seed'] for layout in layouts],
                    'outputs': {path.relative_to(staging).as_posix(): digest(path.read_bytes())
                                for path in sorted(staging.rglob('*')) if path.is_file()}}
        (staging / 'manifest.json').write_bytes(encode(manifest))
        check_cancel(cancel)
        try:
            os.rename(staging, destination)
        except OSError:
            if not destination.exists():
                raise
            manifest = verify_export(destination, inputs)
        timings['status'] = 'complete'
        report('Universe export complete')
        return {'export_relative_path': relative, 'manifest': manifest}
    except Exception as error:
        timings.update(status='cancelled' if isinstance(error, InterruptedError) else 'failed', error=str(error))
        raise
    finally:
        timings.update(total_seconds=time.monotonic() - started, process_peak_working_set_bytes=peak_memory_bytes())
        (diagnostics / 'timings.json').write_bytes(encode(timings))
        if staging.exists() and staging.resolve().is_relative_to((root / 'exports').resolve()):
            shutil.rmtree(staging)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--collection', required=True)
    parser.add_argument('--collection-revision')
    parser.add_argument('--universe', required=True)
    parser.add_argument('--universe-revision')
    parser.add_argument('--seed', type=int, required=True)
    args = parser.parse_args()
    result = generate_recipe_universe(ROOT, args.collection, args.collection_revision, args.universe,
                                     args.universe_revision, args.seed, progress=print)
    print(result['export_relative_path'])


if __name__ == '__main__':
    main()
