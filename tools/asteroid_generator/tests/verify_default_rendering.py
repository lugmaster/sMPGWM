"""Compare original rendering with commit 6cc9e1e and verify custom presets in Blender."""

import argparse
from copy import deepcopy
import json
from pathlib import Path
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))

from serve import find_blender
from atlas import assemble_atlas
from batch_config import resolve_seeds, variants_per_asteroid
from material_presets import MaterialPresetStore
from PIL import Image


def render_case(directory, blender, preset, variants='all', runner=None, style_seed=660, prop_scale=1.0):
    directory.mkdir()
    config, seeds = resolve_seeds({
        'style_seed': style_seed, 'shape_seed': 23456, 'spin_seed': 34567,
        'resolution': 32, 'frame_count': 2, 'template': 'realistic',
        'variants': variants, 'material_preset_id': preset['id'],
        'material_preset_revision': preset['revision'],
        'prop_scale_min': prop_scale, 'prop_scale_max': prop_scale,
    }, len(preset['materials']))
    request_path = directory / 'request.json'
    request_path.write_text(json.dumps({
        'config': config, 'seeds': seeds, 'material_preset': preset,
    }), encoding='utf-8')
    log_path = directory / 'blender.log'
    print(f'Rendering {directory.name}...', flush=True)
    with log_path.open('w', encoding='utf-8') as log:
        process = subprocess.run([
            str(blender), '-b', str(ROOT / 'asteroid_workshop.blend'),
            '--python-exit-code', '1', '--python', str(runner or ROOT / 'batch_runner.py'),
            '--', str(request_path),
        ], cwd=ROOT, stdout=log, stderr=subprocess.STDOUT, timeout=300)
    if process.returncode:
        raise AssertionError(log_path.read_text(encoding='utf-8', errors='replace')[-6000:])
    manifest_path = directory / 'rendered' / 'render_manifest.json'
    result = assemble_atlas(manifest_path, directory, config)
    expected_variants = variants_per_asteroid(config, len(preset['materials']))
    assert result['variant_count'] == expected_variants, result
    assert result['frame_count'] == expected_variants * 2, result
    metadata = json.loads((directory / 'atlas.json').read_text(encoding='utf-8'))
    manifest = json.loads(manifest_path.read_text(encoding='utf-8'))
    frames = {}
    with Image.open(directory / 'atlas.png') as source:
        atlas = source.convert('RGBA')
    for frame in metadata['frames']:
        x, y = frame['x'], frame['y']
        tile = atlas.crop((x, y, x + 32, y + 32))
        alpha = tile.getchannel('A')
        assert alpha.getbbox(), f'{directory.name}: empty frame {frame}'
        for edge in ((0, 0, 32, 1), (0, 31, 32, 32), (0, 0, 1, 32), (31, 0, 32, 32)):
            assert alpha.crop(edge).getbbox() is None, f'{directory.name}: clipped frame {frame}'
        frames.setdefault(frame['material_id'], []).append(tile.tobytes())
    for item in manifest['items']:
        with Image.open(directory / 'rendered' / item['spritesheet']) as source:
            sheet = source.convert('RGBA')
        for index in range(2):
            tile = sheet.crop((index * 32, 0, (index + 1) * 32, 32))
            assert tile.tobytes() == frames[item['variant']][index], 'Atlas pixels differ from spritesheet.'
    return frames, manifest


def verify_material_roughness(directory, blender):
    script = directory / 'verify_material_nodes.py'
    script.write_text("import sys\nsys.path.insert(0, " + repr(str(ROOT)) + ")\n" + r"""
import bpy
from material_renderer import material_for_preset

def roughness_state(material):
    return [(node.name, node.inputs['Roughness'].default_value,
             [(link.from_node.name, link.from_socket.identifier) for link in node.inputs['Roughness'].links])
            for node in material.node_tree.nodes if node.type == 'BSDF_PRINCIPLED']

for family in ('Ore1', 'BlackCrystal'):
    source = next(material for obj in bpy.data.collections['Props'].children[family].objects
                  for material in obj.data.materials if material and material.use_nodes
                  and roughness_state(material))
    before = roughness_state(source)
    settings = dict(use_original=False, color='#aa5500', brightness=1.0, roughness=0.123)
    for preserve in (None, True):
        options = dict(settings)
        if preserve is not None:
            options['use_original_roughness'] = preserve
        recolored = material_for_preset(source, family, options, {})
        assert recolored != source
        assert roughness_state(recolored) == before, family + ': recoloring changed source roughness'
    overridden = material_for_preset(source, family, dict(settings, use_original_roughness=False), {})
    for name, value, links in roughness_state(overridden):
        assert abs(value - 0.123) < 1e-6 and not links, family + ': explicit roughness override failed'
    assert roughness_state(source) == before, family + ': source material was modified'
print('PASS: ore/crystal recoloring preserves original roughness links/values; explicit override works.')
""", encoding='utf-8')
    result = subprocess.run([
        str(blender), '-b', str(ROOT / 'asteroid_workshop.blend'), '--python-exit-code', '1',
        '--python', str(script),
    ], cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, encoding='utf-8', timeout=60)
    assert result.returncode == 0, result.stdout[-6000:]
    print('PASS: source roughness survives recoloring; explicit roughness overrides work.', flush=True)


def historical_runner(directory):
    generator = directory / 'original_generator.py'
    runner = directory / 'original_runner.py'
    for filename, destination in (('asteroid_generator.py', generator), ('batch_runner.py', runner)):
        source = subprocess.check_output([
            'git', 'show', f'6cc9e1e:tools/asteroid_generator/{filename}',
        ], cwd=ROOT, text=True, encoding='utf-8')
        if filename == 'batch_runner.py':
            source = source.replace('ROOT = Path(__file__).resolve().parent', f'ROOT = Path({str(ROOT)!r})')
            source = source.replace("str(ROOT / 'asteroid_generator.py')", repr(str(generator)))
        destination.write_text(source, encoding='utf-8')
    return runner


def verify(directory, blender):
    store = MaterialPresetStore(directory / 'presets')
    original = store.get('default')
    runner = historical_runner(directory)
    for mode, seed in (('all', 660), ('pair', 666), ('plain', 12346)):
        baseline, _ = render_case(directory / f'original-{mode}', blender, original,
                                  variants=mode, runner=runner, style_seed=seed)
        restored, _ = render_case(directory / f'restored-{mode}', blender, original,
                                  variants=mode, style_seed=seed)
        assert restored == baseline, f'{mode}: decoded pixels differ from commit 6cc9e1e.'
        print(f'PASS: {mode} mode matches commit 6cc9e1e pixel-for-pixel.', flush=True)

    materials = original['materials']
    custom = {
        'Ore1': dict(materials['Ore1'], name='Iron'),
        'Ore9': dict(materials['Ore1'], source_family='Ore1', name='Copper',
                     use_original=False, color='#ff5500'),
        'BlueCrystal': deepcopy(materials['BlueCrystal']),
        'Crystal1': dict(materials['BlackCrystal'], source_family='BlackCrystal', name='VioletGem',
                         use_original=False, color='#aa22ff'),
        'Crystal2': dict(materials['BlackCrystal'], source_family='BlackCrystal', name='GreenGem',
                         use_original=False, color='#22ff22'),
    }
    preset = store.save({'id': None, 'base_revision': 0, 'name': 'Two ores three crystals', 'materials': custom})
    frames, manifest = render_case(directory / 'custom', blender, preset, prop_scale=1.4)
    assert set(frames) == {'plain', *custom}, 'Custom preset did not export its six requested variants.'
    assert frames['Ore9'] != frames['Ore1'], 'Ore color override did not change pixels.'
    assert frames['Crystal1'] != frames['Crystal2'], 'Crystal colors sharing a shape did not differ.'
    for item in manifest['items']:
        name = custom.get(item['variant'], {}).get('name', item['variant'])
        assert item['export_name'] == name and name in Path(item['spritesheet']).name
    empty = store.save({'id': None, 'base_revision': 0, 'name': 'Empty', 'materials': {}})
    for mode in ('all', 'pair'):
        frames, _ = render_case(directory / f'empty-{mode}', blender, empty, variants=mode)
        assert set(frames) == {'plain'}, 'An empty preset must export only the plain rock.'
    print('PASS: custom counts, names, colors, source aliases, attachment scale and empty presets; '
          'all exported frames are nonempty and unclipped.', flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--blender', help='Override the Blender executable path.')
    parser.add_argument('--materials-only', action='store_true', help='Inspect material nodes without rendering.')
    arguments = parser.parse_args()
    blender = find_blender(arguments.blender)
    if not blender.is_file():
        parser.error(f'Blender executable not found: {blender}')
    with tempfile.TemporaryDirectory(prefix='asteroid-default-rendering-') as temporary:
        directory = Path(temporary)
        verify_material_roughness(directory, blender)
        if not arguments.materials_only:
            verify(directory, blender)


if __name__ == '__main__':
    main()
