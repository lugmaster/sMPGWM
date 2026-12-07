"""Render different presets with one seed triplet and compare the unchanged rocks."""

import argparse
from copy import deepcopy
from pathlib import Path
import re
import tempfile

from verify_default_rendering import render_case
from material_presets import MaterialPresetStore
from serve import find_blender


SEEDS = {'style_seed': 1191797961, 'shape_seed': 1593667959, 'spin_seed': 1919496397}


def render(directory, blender, preset, **options):
    frames, _ = render_case(directory, blender, preset, template='pixel-art-dusty-space',
                            resolution=options.pop('resolution', 64), **SEEDS, **options)
    log = (directory / 'blender.log').read_text(encoding='utf-8', errors='replace')
    textures = set(re.findall(r'Rendering [^:]+: texture=([^,\s]+)', log))
    scales = re.findall(r'Final asteroid scaling factor: ([^\r\n]+)', log)
    assert len(textures) == 1, f'{directory.name}: missing or inconsistent rock texture.'
    assert len(scales) == 1, f'{directory.name}: missing or inconsistent shared framing.'
    return frames, (textures, scales)


def verify(directory, blender):
    directory.mkdir(parents=True, exist_ok=True)
    store = MaterialPresetStore(directory / 'presets')
    materials = store.get('default')['materials']
    materials['Ore1'].update(use_original=False, color='#f25219')
    materials['BlackCrystal'].update(use_original=False, color='#8425ed')
    sparse = deepcopy(materials)
    del sparse['WhiteCrystal']
    del sparse['YellowCrystal']
    expanded = deepcopy(materials)
    expanded['Ore9'] = dict(materials['Ore1'], source_family='Ore1', name='CopperAlias')

    def save(name, entries):
        return store.save({'id': None, 'base_revision': 0, 'name': name, 'materials': entries})

    sparse_preset = save('Fourteen materials', sparse)
    expanded_preset = save('Seventeen materials', expanded)
    baseline, signature = render(directory / 'fourteen', blender, sparse_preset)
    larger, larger_signature = render(directory / 'seventeen', blender, expanded_preset)
    assert len(baseline) == 15 and len(larger) == 18
    assert signature == larger_signature, 'Changing preset size changed texture or framing.'
    for family, frames in baseline.items():
        assert frames == larger[family], f'{family}: unrelated preset entries changed pixels.'

    recolored = deepcopy(expanded)
    recolored['Ore1']['color'] = '#28d7c8'
    recolored['BlackCrystal']['color'] = '#f6bc24'
    colors, color_signature = render(directory / 'colors', blender, save('New colors', recolored))
    assert signature == color_signature
    for family, frames in larger.items():
        if family in ('Ore1', 'BlackCrystal'):
            assert frames != colors[family], f'{family}: new hex color did not affect pixels.'
        else:
            assert frames == colors[family], f'{family}: another material recolored this variant.'

    different_shape = deepcopy(expanded)
    different_shape['BlackCrystal']['source_family'] = 'BlueCrystal'
    shapes, shape_signature = render(directory / 'source_shape', blender, save('New source shape', different_shape))
    assert signature == shape_signature
    assert shapes['BlackCrystal'] != larger['BlackCrystal'], 'Source shape change had no visible effect.'
    for family, frames in larger.items():
        if family != 'BlackCrystal':
            assert frames == shapes[family], f'{family}: another source shape changed this variant.'

    empty = save('No attachments', {})
    for name, preset, mode, plain_key in (
            ('empty', empty, 'all', 'plain'),
            ('empty_pair', empty, 'pair', 'plain'),
            ('plain', expanded_preset, 'plain', 'plain'),
            ('pair', sparse_preset, 'pair', 'without_props')):
        output, output_signature = render(directory / name, blender, preset, variants=mode)
        assert signature == output_signature, f'{name}: texture/framing changed.'
        assert output[plain_key] == baseline['plain'], f'{name}: base rock pixels changed.'

    narrow = save('One crystal', {'BlackCrystal': deepcopy(materials['BlackCrystal'])})
    rectangular, rectangular_signature = render(directory / 'rectangular_one', blender, narrow,
                                                resolution='64x128', prop_scale=3.0)
    rectangular_more, rectangular_more_signature = render(
        directory / 'rectangular_many', blender, expanded_preset, resolution='64x128', prop_scale=3.0)
    assert rectangular_signature == rectangular_more_signature
    for family, frames in rectangular.items():
        assert frames == rectangular_more[family], f'{family}: rectangular framing depends on preset.'
    print('PASS: identical rocks and shared variants across 0/1/14/17 materials, color changes, '
          'source-shape changes, all/pair/plain export, and large rectangular attachments; '
          'all still/APNG/spritesheet/atlas pixels match and frames remain unclipped.', flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--blender', help='Override the Blender executable path.')
    parser.add_argument('--output', type=Path, help='Keep comparison renders in a new directory.')
    args = parser.parse_args()
    blender = find_blender(args.blender)
    if not blender.is_file():
        parser.error(f'Blender executable not found: {blender}')
    if args.output:
        if args.output.exists():
            parser.error('--output must identify a new directory.')
        verify(args.output, blender)
    else:
        with tempfile.TemporaryDirectory(prefix='asteroid-preset-stability-') as temporary:
            verify(Path(temporary), blender)


if __name__ == '__main__':
    main()
