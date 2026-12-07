"""Render both rectangular frame orientations and verify their exported pixels."""

import argparse
import json
from pathlib import Path
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))

from serve import find_blender
from atlas import assemble_atlas
from batch_config import frame_dimensions, resolve_seeds
from material_presets import MaterialPresetStore
from PIL import Image


def pixel_bytes(image):
    # Indexed PNGs and APNGs may encode different RGB values beneath zero alpha.
    return image.convert('RGBA').convert('RGBa').tobytes()


def render_case(directory, blender, preset, resolution, template):
    directory.mkdir()
    config, seeds = resolve_seeds({
        'style_seed': 660, 'shape_seed': 23456, 'spin_seed': 34567,
        'resolution': resolution, 'frame_count': 2, 'template': template, 'generate_compounds': False,
        'material_preset_id': preset['id'], 'material_preset_revision': preset['revision'],
    }, len(preset['materials']))
    width, height = frame_dimensions(config)
    request_path = directory / 'request.json'
    request_path.write_text(json.dumps({
        'config': config, 'seeds': seeds, 'material_preset': preset,
    }), encoding='utf-8')
    log_path = directory / 'blender.log'
    print(f'Rendering {resolution}, {template}...', flush=True)
    with log_path.open('w', encoding='utf-8') as log:
        result = subprocess.run([
            str(blender), '-b', str(ROOT / 'asteroid_workshop.blend'),
            '--python-exit-code', '1', '--python', str(ROOT / 'batch_runner.py'),
            '--', str(request_path),
        ], cwd=ROOT, stdout=log, stderr=subprocess.STDOUT, timeout=300)
    assert result.returncode == 0, log_path.read_text(encoding='utf-8', errors='replace')[-6000:]
    manifest_path = directory / 'rendered' / 'render_manifest.json'
    manifest = json.loads(manifest_path.read_text(encoding='utf-8'))
    result = assemble_atlas(manifest_path, directory, config)
    metadata = json.loads((directory / 'atlas.json').read_text(encoding='utf-8'))
    for value in (manifest, metadata):
        assert value['schema_version'] == 2, value
        assert (value['frame_width'], value['frame_height']) == (width, height), value
        assert 'frame_size' not in value, 'Rectangular metadata must not imply square frames.'
    assert result['variant_count'] == 3 and result['frame_count'] == 6, result
    assert (result['frame_width'], result['frame_height']) == (width, height), result
    assert result['width'] == width * 3 and result['height'] == height * 2, result
    expected_ids = ['plain', 'Ore9', 'Crystal1']
    assert [frame['material_id'] for frame in metadata['frames'][::2]] == expected_ids
    with Image.open(directory / 'atlas.png') as source:
        assert source.size == (result['width'], result['height'])
        atlas = source.convert('RGBA')
    frames = {}
    ratios = []
    for slot, frame in enumerate(metadata['frames']):
        x, y = frame['x'], frame['y']
        assert (frame['width'], frame['height']) == (width, height)
        assert (x, y) == (slot % 3 * width, slot // 3 * height)
        assert frame['frame_index'] == slot % 2
        tile = atlas.crop((x, y, x + width, y + height))
        alpha = tile.getchannel('A')
        bounds = alpha.getbbox()
        assert bounds, f'{directory.name}: empty frame {frame}'
        assert bounds[0] > 0 and bounds[1] > 0 and bounds[2] < width and bounds[3] < height, (
            f'{directory.name}: clipped frame {frame}, bounds {bounds}')
        frames.setdefault(frame['material_id'], []).append(pixel_bytes(tile))
        if frame['material_id'] == 'plain':
            ratios.append((bounds[2] - bounds[0]) / (bounds[3] - bounds[1]))
    assert frames['Ore9'] != frames['plain'], 'Ore variant is indistinguishable from plain.'
    assert frames['Crystal1'] != frames['plain'], 'Crystal variant is indistinguishable from plain.'
    assert {item['variant'] for item in manifest['items']} == set(expected_ids)
    for item in manifest['items']:
        name = preset['materials'].get(item['variant'], {}).get('name', 'plain')
        assert item['export_name'] == name
        assert name in Path(item['spritesheet']).name
        with Image.open(directory / 'rendered' / item['spritesheet']) as source:
            assert source.size == (width * 2, height)
            sheet = source.convert('RGBA')
        for index in range(2):
            tile = sheet.crop((index * width, 0, (index + 1) * width, height))
            assert pixel_bytes(tile) == frames[item['variant']][index], 'Atlas/spritesheet pixels differ.'
        with Image.open(directory / 'rendered' / item['sprite']) as source:
            assert source.size == (width, height)
            assert pixel_bytes(source) == frames[item['variant']][0]
        with Image.open(directory / 'rendered' / item['animation']) as source:
            assert source.size == (width, height) and source.n_frames == 2
            for index in range(2):
                source.seek(index)
                assert pixel_bytes(source) == frames[item['variant']][index]
    return ratios


def verify(directory, blender):
    store = MaterialPresetStore(directory / 'presets')
    original = store.get('default')['materials']
    preset = store.save({
        'id': None, 'base_revision': 0, 'name': 'Rectangular export check',
        'materials': {
            'Ore9': dict(original['Ore1'], source_family='Ore1', name='Copper',
                         use_original=False, color='#ff6600'),
            'Crystal1': dict(original['BlackCrystal'], source_family='BlackCrystal', name='VioletGem',
                             use_original=False, color='#aa33ff'),
        },
    })
    for template in ('realistic', 'pixel-art-sweetie-16-32x'):
        portrait = render_case(directory / f'{template}-portrait', blender, preset, '64x128', template)
        landscape = render_case(directory / f'{template}-landscape', blender, preset, '128x64', template)
        for portrait_ratio, landscape_ratio in zip(portrait, landscape):
            assert abs(portrait_ratio / landscape_ratio - 1) < 0.15, (
                f'{template}: asteroid proportions changed with frame orientation: '
                f'{portrait_ratio} versus {landscape_ratio}')
    print('PASS: portrait/landscape realistic and pixel-art exports have correct dimensions, '
          'metadata, order, names, matching pixels, unclipped margins, and stable proportions.', flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--blender', help='Override the Blender executable path.')
    arguments = parser.parse_args()
    blender = find_blender(arguments.blender)
    if not blender.is_file():
        parser.error(f'Blender executable not found: {blender}')
    with tempfile.TemporaryDirectory(prefix='asteroid-rectangular-frames-') as temporary:
        verify(Path(temporary), blender)


if __name__ == '__main__':
    main()
