"""Move size eligibility into collections while preserving orb recipes and history."""

import argparse
from copy import deepcopy
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import re
import tempfile

from orb_editor.orb_model import orb_revision, validate_collection
from orb_editor.preset_store import digest, encode
from orb_editor.recipe_store import DEFAULT_IDS

REPORT = 'collection_size_types_migration.json'


def inside(root, path):
    path = path.absolute()
    if path.resolve() != path or not path.is_relative_to(root) or path == root:
        raise ValueError('Migration path must remain inside its root without symbolic links')
    return path


def write(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    descriptor, temporary = tempfile.mkstemp(dir=path.parent, suffix='.tmp')
    try:
        with os.fdopen(descriptor, 'wb') as stream:
            stream.write(data)
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(temporary, path)
    finally:
        if os.path.exists(temporary):
            os.unlink(temporary)


def convert_orb(orb):
    result = deepcopy(orb)
    if result.get('model_version') not in (2, 3):
        raise ValueError('Unsupported orb model for migration')
    result.pop('size_types', None)
    result['model_version'] = 3
    result['revision'] = orb_revision(result)
    return result


def convert_bundle(bundle):
    result = deepcopy(bundle)
    content = result['content']
    if content['model_version'] == 4:
        return result
    if content['model_version'] not in (2, 3):
        raise ValueError('Unsupported bundled collection for migration')
    sizes, pins, orbs = {}, [], []
    for previous in content['orb_presets']:
        orb = convert_orb(previous)
        identity = orb['orb_preset_id']
        sizes[identity] = list(previous['size_types'])
        owned = {'model_version': 2, 'seed_policy': content['seed_policy'], 'orb_presets': [orb],
                 'colors': {item['color_preset_id']: deepcopy(content['colors'][item['color_preset_id']])
                            for item in orb['tuples']}}
        manifest = {'format_version': 2, 'kind': 'orb_preset', 'name': orb['name'], 'content': owned}
        pins.append({'orb_preset_id': identity, 'revision': digest(encode(manifest)), 'manifest': manifest})
        orbs.append(orb)
    content.update(model_version=4, orb_presets=orbs, member_sizes=sizes, member_pins=pins)
    result['bundle_version'] = 2
    return result


def migrate(root):
    root = Path(root).resolve()
    report_path = inside(root, root / REPORT)
    if report_path.is_file():
        return json.loads(report_path.read_bytes())
    catalogue = {item['id']: item for item in json.loads((root / 'orb_editor/collection_types.json').read_bytes())}
    bundle_path = inside(root, root / 'orb_editor/defaults/orb_collection.json')
    bundle = convert_bundle(json.loads(bundle_path.read_bytes()))
    validate_collection(bundle['content'], catalogue, allow_incomplete=False)
    plans = []
    for header_path in sorted((root / 'orb_presets').glob('*/preset.json')):
        inside(root, header_path)
        header = json.loads(header_path.read_bytes())
        identity = header_path.parent.name
        if (not re.fullmatch('[a-f0-9]{32}', identity) or header.get('id') != identity
                or header.get('kind') != 'orb_preset' or header.get('format_version') != 2):
            raise ValueError('Invalid orb library header')
        revisions = []
        mapping = {}
        for path in sorted(header_path.parent.joinpath('revisions').glob('*.json')):
            inside(root, path)
            original = path.read_bytes()
            if digest(original) != path.stem:
                raise ValueError('Altered orb revision: ' + str(path))
            manifest = json.loads(original)
            if manifest.get('format_version') != 2 or manifest.get('kind') != 'orb_preset':
                raise ValueError('Invalid orb revision envelope')
            content = manifest['content']
            if content.get('model_version') != 2 or len(content['orb_presets']) != 1:
                raise ValueError('Invalid individual orb content')
            orb = content['orb_presets'][0]
            if orb['orb_preset_id'] != identity or orb['name'] != manifest['name']:
                raise ValueError('Orb identity or name mismatch')
            content['orb_presets'][0] = convert_orb(orb)
            validate_collection(content, catalogue, allow_incomplete=True)
            data = encode(manifest)
            revision = digest(data)
            destination = inside(root, path.parent / (revision + '.json'))
            legacy = inside(root, header_path.parent / 'legacy_revisions' / path.name)
            for target, expected in ((destination, data), (legacy, original)):
                if target.exists() and target.read_bytes() != expected:
                    raise ValueError('Migration would overwrite different content: ' + str(target))
            mapping[path.stem] = revision
            revisions.append((path, destination, legacy, data))
        if header['current_revision'] not in mapping:
            raise ValueError('Current orb revision is missing')
        header['current_revision'] = mapping[header['current_revision']]
        plans.append((header_path, header, revisions, mapping))
    collections = inside(root, root / 'orb_collections')
    existing = list(collections.glob('*/preset.json'))
    for path in collections.rglob('*'):
        inside(root, path)
    timestamp = datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S%fZ')
    backup = inside(root, root / 'backfolder' / ('collection_size_types_' + timestamp) / 'orb_collections')
    default_id = DEFAULT_IDS['orb_collection']
    default_folder = inside(root, collections / default_id)
    manifest = {'format_version': 2, 'kind': 'orb_collection', 'name': bundle['name'], 'content': bundle['content']}
    default_data = encode(manifest)
    default_revision = digest(default_data)
    default_header = {'format_version': 2, 'kind': 'orb_collection', 'id': default_id,
                      'name': bundle['name'], 'current_revision': default_revision}
    assets = [('attribution/LICENSE.PixelPlanets', (root / 'orb_editor/defaults/LICENSE.PixelPlanets').read_bytes())]
    previews = root / 'orb_editor/defaults/previews'
    for path in sorted(previews.rglob('*')):
        inside(root, path)
        if path.is_file():
            assets.append(('previews/' + path.relative_to(previews).as_posix(), path.read_bytes()))
    report = {'migration_version': 1, 'orb_presets': len(plans),
              'orb_revisions': sum(len(plan[2]) for plan in plans), 'archived_collections': len(existing),
              'collection_backup': backup.relative_to(root).as_posix() if collections.exists() else None,
              'default_collection': default_id,
              'orb_revision_maps': {header['id']: mapping for _, header, _, mapping in plans}}
    for header_path, header, revisions, mapping in plans:
        for path, destination, legacy, data in revisions:
            if path == destination:
                continue
            write(destination, data)
        write(header_path, encode(header))
        for path, destination, legacy, data in revisions:
            if path == destination:
                continue
            legacy.parent.mkdir(parents=True, exist_ok=True)
            inside(root, path).replace(inside(root, legacy))
    if collections.exists():
        backup.parent.mkdir(parents=True, exist_ok=True)
        inside(root, collections).rename(inside(root, backup))
    write(bundle_path, json.dumps(bundle, indent=2, ensure_ascii=False).encode() + b'\n')
    for relative, data in assets:
        write(inside(root, default_folder / relative), data)
    write(inside(root, default_folder / 'revisions' / (default_revision + '.json')), default_data)
    write(inside(root, default_folder / 'preset.json'), encode(default_header))
    write(report_path, json.dumps(report, indent=2).encode() + b'\n')
    return report


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', type=Path, default=Path(__file__).resolve().parent)
    args = parser.parse_args()
    summary = migrate(args.root)
    print(json.dumps({key: value for key, value in summary.items() if key != 'orb_revision_maps'}, indent=2))
