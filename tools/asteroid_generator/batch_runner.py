"""Blender entry point for an isolated, validated web batch."""

import json
from pathlib import Path
import runpy
import sys

ROOT = Path(__file__).resolve().parent
sys.path.insert(0, str(ROOT))

from batch_config import frame_dimensions, validate_config
from appearance_settings import appearance_overrides
from material_presets import validate_snapshot


def main():
    arguments = sys.argv[sys.argv.index('--') + 1:]
    if len(arguments) != 1:
        raise ValueError('Expected one batch request JSON path after --.')
    request_path = Path(arguments[0]).resolve()
    request = json.loads(request_path.read_text(encoding='utf-8'))
    config = validate_config(request['config'])
    preset = request.get('material_preset')
    if preset is not None:
        preset = validate_snapshot(preset)
        if (preset['id'] != config['material_preset_id']
                or preset['revision'] != config['material_preset_revision']):
            raise ValueError('Material preset snapshot does not match the pinned settings.')
    elif config['material_preset_id'] != 'default':
        raise ValueError('The batch is missing its material preset snapshot.')
    material_count = len(preset['materials']) if preset is not None else 16
    config = validate_config(config, material_count)
    seeds = request['seeds']
    if type(seeds) is not dict or set(seeds) != {'style', 'shape', 'spin'}:
        raise ValueError('Expected style, shape and spin seed lists.')
    for kind in ('style', 'shape', 'spin'):
        if type(seeds[kind]) is not list or len(seeds[kind]) != config['asteroid_count']:
            raise ValueError('Seed count does not match asteroid count.')
        if any(type(value) is not int or not 0 <= value <= 2147483647 for value in seeds[kind]):
            raise ValueError('Invalid resolved seed.')
    output = request_path.parent / 'rendered'
    output.mkdir(exist_ok=True)
    frame_width, frame_height = frame_dimensions(config)
    overrides = {
        'OUTPUT_PATH': str(output),
        'ASTEROID_COUNT': config['asteroid_count'],
        'FRAME_COUNT': config['frame_count'],
        'RESOLUTION_MAX': max(frame_width, frame_height),
        'FRAME_WIDTH': frame_width,
        'FRAME_HEIGHT': frame_height,
        'MARGIN_PIXELS': config['margin'],
        'SCALE_TO_FIT': True,
        'CREATE_ASTEROIDS_ONLY': False,
        'EXPORT_ALL_PROP_TYPES': config['variants'] == 'all',
        'EXPORT_PROP_PAIR': config['variants'] == 'pair' and material_count > 0,
        'PROP_CHANCE': 0.0 if config['variants'] == 'plain' else 1.0,
        'PROP_COUNT_MIN': config['prop_count_min'],
        'PROP_COUNT_MAX': config['prop_count_max'],
        'PROP_SCALE_MIN': config['prop_scale_min'],
        'PROP_SCALE_MAX': config['prop_scale_max'],
        'ONLY_Z_ROTATION': config['rotation'] == 'z',
        'TEMPLATE': config['template'],
    }
    overrides.update(appearance_overrides(config['template'], config['appearance_settings']))
    runpy.run_path(str(ROOT / 'asteroid_generator.py'), run_name='__main__',
                  init_globals={'_BATCH_CONFIG': overrides, '_BATCH_SEEDS': seeds, '_MATERIAL_PRESET': preset})


if __name__ == '__main__':
    main()
