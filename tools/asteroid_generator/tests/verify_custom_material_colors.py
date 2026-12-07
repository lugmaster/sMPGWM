"""Render custom pixel-art colors and verify masks, palettes, and exports."""

import json
from pathlib import Path
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))
try:
    import numpy as np
except ImportError:
    raise SystemExit('Run with Blender Python and python_deps on PYTHONPATH.')
from PIL import Image

from atlas import assemble_atlas
from batch_config import resolve_seeds
from custom_material_palette import trim_material_mask
from material_presets import MaterialPresetStore
from serve import find_blender


def render_case(directory, preset, enabled):
    directory.mkdir()
    config, seeds = resolve_seeds({
        'frame_count': 2, 'generate_compounds': False, 'resolution': 64, 'margin': 4,
        'template': 'pixel-art-dusty-space',
        'appearance_settings': {'preserve_custom_colors': enabled},
        'material_preset_id': preset['id'], 'material_preset_revision': preset['revision'],
    }, len(preset['materials']))
    request_path = directory / 'request.json'
    request_path.write_text(json.dumps({'config': config, 'seeds': seeds, 'material_preset': preset}))
    print(f'Rendering {directory.name}...', flush=True)
    with (directory / 'render.log').open('w') as log:
        result = subprocess.run([str(find_blender()), '-b', str(ROOT / 'asteroid_workshop.blend'),
                                 '--python-exit-code', '1', '--python', str(ROOT / 'batch_runner.py'),
                                 '--', str(request_path)], cwd=ROOT, stdout=log, stderr=subprocess.STDOUT, timeout=300)
    assert result.returncode == 0, (directory / 'render.log').read_text()[-6000:]
    rendered = directory / 'rendered'
    manifest_path = rendered / 'render_manifest.json'
    assemble_atlas(manifest_path, directory, config)
    manifest = json.loads(manifest_path.read_text())
    metadata = json.loads((directory / 'atlas.json').read_text())
    frames = {}
    masks = {}
    with Image.open(directory / 'atlas.png') as image:
        atlas = image.convert('RGBA')
    for item in manifest['items']:
        family = item['variant']
        with Image.open(rendered / item['spritesheet']) as image:
            sheet = image.convert('RGBA')
        frames[family] = [np.array(sheet.crop((index * 64, 0, (index + 1) * 64, 64))) for index in range(2)]
        with Image.open(rendered / item['sprite']) as image:
            assert np.array_equal(np.array(image.convert('RGBA')), frames[family][0])
        with Image.open(rendered / item['animation']) as image:
            for index in range(2):
                image.seek(index)
                assert np.array_equal(np.array(image.convert('RGBA')), frames[family][index])
        for frame in metadata['frames']:
            if frame['material_id'] == family:
                tile = atlas.crop((frame['x'], frame['y'], frame['x'] + 64, frame['y'] + 64))
                assert np.array_equal(np.array(tile), frames[family][frame['frame_index']])
        mask_name = Path(item['spritesheet']).stem.removeprefix('spritesheet_')
        mask_directory = rendered / 'material_masks' / mask_name
        if mask_directory.exists():
            masks[family] = []
            for index in range(2):
                with Image.open(mask_directory / f'mask_{index:04d}.png') as image:
                    data = np.array(image.convert('RGBA'))
                    mask = Image.fromarray(np.where((data[..., 0] > 127) & (data[..., 3] > 127), 255, 0).astype(np.uint8))
                    data[..., 3] = np.where(data[..., 3] > 127, 255, 0)
                    masks[family].append(np.asarray(trim_material_mask(Image.fromarray(data), mask, 1)) > 0)
    return frames, masks


def verify(directory):
    store = MaterialPresetStore(directory / 'presets')
    source = store.get('default')['materials']
    materials = {
        'Ore1': dict(source['Ore1'], use_original=False, color='#fe3412'),
        'BlueCrystal': dict(source['BlueCrystal'], use_original=False, color='#a815ef'),
        'GreenCrystal': source['GreenCrystal'],
    }
    preset = store.save({'id': None, 'base_revision': 0, 'name': 'Custom palette check', 'materials': materials})
    baseline, _ = render_case(directory / 'off', preset, False)
    enabled, masks = render_case(directory / 'on', preset, True)
    for family in ('plain', 'GreenCrystal'):
        for first, second in zip(baseline[family], enabled[family]):
            assert np.array_equal(first, second), f'{family} changed unexpectedly.'
    for family in ('Ore1', 'BlueCrystal'):
        colors = set()
        changed = 0
        for first, second, mask in zip(baseline[family], enabled[family], masks[family]):
            assert np.array_equal(first[..., 3], second[..., 3]), 'Silhouette alpha changed.'
            assert np.array_equal(first[~mask], second[~mask]), f'{family}: rock or outline pixels changed.'
            changed += np.count_nonzero(np.any(first[mask] != second[mask], axis=1))
            colors.update(tuple(color) for color in second[..., :3][mask])
        assert changed > 0, f'{family}: custom color did not affect output.'
        assert 1 < len(colors) <= 8, f'{family}: custom palette must be shared across the rotation.'
    materials['Ore1']['color'] = '#20e8bb'
    materials['BlueCrystal']['color'] = '#ffbd16'
    recolored = store.save({'id': preset['id'], 'base_revision': preset['revision'],
                           'name': 'Custom palette check', 'materials': materials})
    changed, _ = render_case(directory / 'new_colors', recolored, True)
    for family in ('plain', 'GreenCrystal'):
        for first, second in zip(enabled[family], changed[family]):
            assert np.array_equal(first, second), f'{family}: hex change affected unrelated pixels.'
    for family in ('Ore1', 'BlueCrystal'):
        assert any(not np.array_equal(first, second) for first, second in zip(enabled[family], changed[family]))
    print('PASS: custom hex colors, eight shared shades, unchanged rocks/outlines/original materials, '
          'and matching still/APNG/spritesheet/atlas pixels.', flush=True)


if __name__ == '__main__':
    with tempfile.TemporaryDirectory(prefix='asteroid-custom-colors-') as temporary:
        verify(Path(temporary))
