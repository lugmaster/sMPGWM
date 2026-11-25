"""Generate worlds from two independent, pinned recipe-library revisions."""

import argparse
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import shutil
import tempfile
import threading
import time
import uuid

from collection_catalogue import read_types
from collection_metrics import peak_memory_bytes
from generate import contact_sheet, image_dependencies, overview, texture_pixels
from layout import iter_bodies
from map_render import render_map
from orb_model import coverage, SEED_POLICY, SELECTION_POLICY, TUPLE_SELECTION_POLICY, validate_collection
from preset_store import digest, encode
from recipe_renderer import (check_cancel, prepare_derivative, prepare_source, source_identity,
                             ensure_sources_available, local_path, RESIZE_VERSION)
from recipe_store import RecipeStore
from universe_generation import build_universe
from universe_settings import resolve_config, validate_settings

ROOT = Path(__file__).resolve().parent


def implementation_version():
    files = ('recipe_generate.py', 'recipe_renderer.py', 'orb_model.py', 'layout.py', 'map_render.py',
             'generate.py', 'collection_catalogue.py', 'collection_renderer.py',
             'universe_generation.py', 'universe_layout.py', 'universe_settings.py')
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
    required = {'inputs.json', 'universe.json', 'recipes.json', 'overview.png', 'orb_catalogue.png', 'LICENSE.PixelPlanets'}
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
    validate_batch(seed, 1)
    validate_settings(universe['content'])
    config = resolve_config(universe['content'], seed)
    config['generation_settings'] = universe['content']
    content = collection['content']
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
    inputs = {'format_version': 3, 'collection_id': collection_id, 'collection_revision': collection_revision,
              'collection_name': collection['name'], 'universe_id': universe_id,
              'universe_revision': universe_revision, 'universe_name': universe['name'],
              'seed': seed, 'layout_count': config['layout_count'], 'seed_policy': SEED_POLICY,
              'selection_policy': SELECTION_POLICY,
              'tuple_selection_policy': TUPLE_SELECTION_POLICY,
              'generation_rules': universe['content']['generator_version'],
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
        stage = time.monotonic()
        report('Layout and selection: generating reproducible universe data')
        world = build_universe(content, universe['content'], seed)
        (staging / 'universe.json').write_bytes(encode(world))
        layout = world['layout']
        timings['placement_restarts'].append(layout['placement_restarts'])
        orb_by_id = {orb['orb_preset_id']: orb for orb in content['orb_presets']}
        for system in layout['systems']:
            for body in iter_bodies(system):
                orb = orb_by_id[body['orb_preset_id']]
                color = content['colors'][body['color_preset_id']]
                frame = body['frame_index']
                source_id, _ = source_identity(orb, color, seed, frame, defaults)
                sources[source_id] = (orb, color, frame)
                chosen[orb['orb_preset_id']] = orb
                body['source_id'] = source_id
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
                    'universe_sha256': digest((staging / 'universe.json').read_bytes()),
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


def validate_batch(seed, output_count):
    if type(output_count) is not int or not 1 <= output_count <= 20:
        raise ValueError('Output count must be an integer in 1..20')
    if type(seed) is not int or not 0 <= seed <= 2**53 - output_count:
        raise ValueError('All output seeds must be integers in 0..9007199254740991')


def generate_recipe_batch(root, collection_id, collection_revision, universe_id, universe_revision,
                          seed, output_count=1, progress=None, cancel=None):
    validate_batch(seed, output_count)
    root = Path(root).resolve()
    collections = RecipeStore(root / 'orb_collections', 'orb_collection', lambda content: None)
    universes = RecipeStore(root / 'universe_presets', 'universe_preset', validate_settings)
    collection_revision, _ = load_pinned(collections, collection_id, collection_revision)
    universe_revision, _ = load_pinned(universes, universe_id, universe_revision)
    report = progress or (lambda message: None)
    cancel = cancel or threading.Event()
    outputs = []
    for index in range(output_count):
        check_cancel(cancel)
        report(f'Universe {index + 1}/{output_count}: seed {seed + index}')
        outputs.append(generate_recipe_universe(
            root, collection_id, collection_revision, universe_id, universe_revision,
            seed + index, progress=report, cancel=cancel))
    return {**outputs[-1], 'outputs': outputs}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--collection', required=True)
    parser.add_argument('--collection-revision')
    parser.add_argument('--universe', required=True)
    parser.add_argument('--universe-revision')
    parser.add_argument('--seed', type=int, required=True)
    parser.add_argument('--output-count', type=int, default=1)
    args = parser.parse_args()
    result = generate_recipe_batch(ROOT, args.collection, args.collection_revision, args.universe,
                                  args.universe_revision, args.seed, args.output_count, progress=print)
    for output in result['outputs']:
        print(output['export_relative_path'])


if __name__ == '__main__':
    main()
