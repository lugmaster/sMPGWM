"""Export the pinned orb collection to the game's runtime catalogue."""
import json
import re
from pathlib import Path


COLLECTION = '0003e5cdfffa464595036ca94d2ef995'
REVISION = '10776c2d59412d71da81db2efe6d7cb665b73adb97a66a5d3b0e42e27496ff77'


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


def runtime_document(collection):
    orbs = []
    ids = set()
    for orb in sorted(collection['orb_presets'], key=lambda p: p['orb_preset_id']):
        orb_id = orb['orb_preset_id']
        name = orb['name']
        if not isinstance(name, str) or not name.strip():
            raise ValueError('Orb preset name is required: ' + orb_id)
        orb_id = re.sub(r'[^a-z0-9]+', '_', name.lower()).strip('_')
        if not orb_id or orb_id in ids:
            raise ValueError('Empty or duplicate celestial ID: ' + orb_id)
        ids.add(orb_id)
        construction = orb['construction']
        orbs.append({
            'id': orb_id, 'name': name, 'scene_type': orb['scene_type'],
            'scene': construction['scene'].replace('res://', 'res://assets/world/celestial/PixelPlanets/'),
            'dither': construction['dither'], 'source_resolution': construction['source_resolution'],
            'layers': construction['layers'], 'palette_groups': construction['palette_groups'],
            'colors': collection['colors'][orb['color_preset_id']]['rgba'],
            'roles': orb['body_roles'], 'sizes': collection['member_sizes'][orb['orb_preset_id']],
            'weight': collection.get('member_weights', {}).get(orb['orb_preset_id'], 1),
        })
    return {'version': 1, 'orbs': orbs}


def export(root):
    workshop = root / 'tools/universe_poc'
    collection = json.loads((workshop / 'orb_collections' / COLLECTION / 'revisions' / (REVISION + '.json')).read_text())['content']
    exported = runtime_document(collection)
    destination = root / 'sMPGWM.Game/assets/game_data/world/celestial_definitions.yml'
    destination.parent.mkdir(parents=True, exist_ok=True)
    destination.write_text('\n'.join(yaml_lines(exported)) + '\n', encoding='utf-8')
    print(f'Exported {len(exported["orbs"])} named orb recipes.')


if __name__ == '__main__':
    export(Path(__file__).resolve().parents[2])
