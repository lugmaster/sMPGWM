"""Export the pinned standard universe's consumed inputs and a parity fixture."""
import hashlib
import json
from pathlib import Path

from generate import encode, generate, SUN_CORE_RADII


COLLECTION = '0003e5cdfffa464595036ca94d2ef995'
REVISION = '61b0baa4cd7ca8fc87afe91a0be718eab26e98760dc11ccc02b62d54507b679f'
SETTINGS = '8b74ec63dedfc29f352ce08b5a7d1abaf50eee555327c29c763bfae1d2dbe37c'


def yaml_lines(value, indent=0):
    pad = ' ' * indent
    if isinstance(value, dict):
        for key, child in value.items():
            if isinstance(child, dict) or isinstance(child, list) and child and isinstance(child[0], dict):
                yield f'{pad}{key}:'
                yield from yaml_lines(child, indent + 2)
            else:
                yield f'{pad}{key}: {json.dumps(child, separators=(",", ": "))}'
    elif isinstance(value, list):
        for child in value:
            lines = list(yaml_lines(child, indent + 2))
            yield pad + '- ' + lines[0].lstrip()
            yield from lines[1:]


def export(root):
    workshop = root / 'tools/universe_poc'
    collection = json.loads((workshop / 'orb_collections' / COLLECTION / 'revisions' / (REVISION + '.json')).read_text())['content']
    saved = json.loads((workshop / 'generation_settings' / (SETTINGS + '.json')).read_text())
    if saved['collection'] != COLLECTION or saved['collection_revision'] != REVISION:
        raise ValueError('The standard settings no longer pin the approved revision')
    settings, seed = saved['settings'], saved['seed']
    orbs = []
    for orb in sorted(collection['orb_presets'], key=lambda p: p['orb_preset_id']):
        construction = orb['construction']
        orbs.append({
            'id': orb['orb_preset_id'], 'scene_type': orb['scene_type'],
            'scene': construction['scene'].replace('res://', 'res://assets/world/celestial/PixelPlanets/'),
            'dither': construction['dither'], 'source_resolution': construction['source_resolution'],
            'layers': construction['layers'], 'palette_groups': construction['palette_groups'],
            'colors': collection['colors'][orb['color_preset_id']]['rgba'],
            'roles': orb['body_roles'], 'sizes': collection['member_sizes'][orb['orb_preset_id']],
            'weight': collection.get('member_weights', {}).get(orb['orb_preset_id'], 1),
        })
    exported = {
        'version': 1, 'seed': seed,
        'layout_seed': hashlib.sha256(encode([collection, settings, seed])).hexdigest(),
        'largest_sun_diameter': 4096,
        'layout': settings['function'], 'margin': settings['margin'], 'systems': settings['systems'],
        'planets': settings['planets'], 'sizes': settings['sizes'], 'moons': settings['moons'], 'orbs': orbs,
    }
    destination = root / 'sMPGWM.Game/assets/game_data/orb_preset.yml'
    destination.write_text('\n'.join(yaml_lines(exported)) + '\n', encoding='utf-8')
    world = generate(collection, settings, seed)
    scale = 4096 / max(2 * SUN_CORE_RADII[b['size']] for b in world['bodies'] if b['role'] == 'suns')
    fixture = {'bounds': [x * scale for x in world['bounds']], 'bodies': []}
    for b in world['bodies']:
        fixture['bodies'].append({
            'id': b['id'], 'parent': b['parent'], 'system': b['system'], 'role': b['role'],
            'x': b['x'] * scale, 'y': b['y'] * scale, 'radius': b['radius'] * scale,
            'preset': b['preset'], 'surface_seed': b['surface_seed'], 'frame_index': b['frame_index'],
            'rotation': b['rotation_radians'], 'light_origin': b['light_origin'],
        })
    fixture_path = root / 'sMPGWM.Tests/UniverseSystem/Fixtures/uv4_small1.json'
    fixture_path.parent.mkdir(parents=True, exist_ok=True)
    fixture_path.write_text(json.dumps(fixture, indent=2) + '\n', encoding='utf-8')
    print(f'Exported {len(orbs)} orb recipes and parity fixture with {len(world["bodies"])} bodies.')


if __name__ == '__main__':
    export(Path(__file__).resolve().parents[2])
