"""Preserve saved recipes while replacing frame selections with one palette per preset."""

from copy import deepcopy
import json
import os
from pathlib import Path
import tempfile

from orb_editor.orb_model import orb_revision, validate_collection
from orb_editor.preset_store import digest, encode

REPORT = 'visual_preset_migration.json'


def inside(root, path):
    path = path.absolute()
    if path.resolve() != path or not path.is_relative_to(root) or path == root:
        raise ValueError('Migration paths must remain inside the root without symbolic links')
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


def palette_ids(orb):
    if orb['model_version'] == 4:
        return [orb['color_preset_id']]
    return list(dict.fromkeys(item['color_preset_id'] for item in orb['tuples']))


def convert_orbs(orb, colors, preferred=None):
    identities = palette_ids(orb)
    if not identities:
        raise ValueError('Cannot migrate a preset without a saved color scheme')
    primary = preferred if preferred in identities else identities[0]
    identities.remove(primary)
    identities.insert(0, primary)
    result = []
    for index, color_id in enumerate(identities):
        value = deepcopy(orb)
        value['model_version'] = 4
        value['color_preset_id'] = color_id
        for key in ('tuples', 'seed_salt', 'seed_policy'):
            value.pop(key, None)
        for key in ('rotation_radians', 'light_origin'):
            value['construction'].pop(key, None)
        if index:
            value['orb_preset_id'] = digest(encode(['single-palette-v1', orb['orb_preset_id'], color_id]))[:32]
            value['name'] = (orb['name'] + ' - ' + colors[color_id]['name'])[:120]
        value['revision'] = orb_revision(value)
        result.append(value)
    return result


def owned_manifest(orb, colors, policy):
    return {'format_version': 2, 'kind': 'orb_preset', 'name': orb['name'], 'content': {
        'model_version': 2, 'seed_policy': policy, 'orb_presets': [orb],
        'colors': {orb['color_preset_id']: deepcopy(colors[orb['color_preset_id']])}}}


def convert_collection(content, preferred):
    result = deepcopy(content)
    result.update(orb_presets=[], colors={}, member_pins=[], member_sizes={})
    for old in content['orb_presets']:
        for orb in convert_orbs(old, content['colors'], preferred.get(old['orb_preset_id'])):
            identity, color = orb['orb_preset_id'], orb['color_preset_id']
            manifest = owned_manifest(orb, content['colors'], content['seed_policy'])
            result['orb_presets'].append(orb)
            result['colors'][color] = deepcopy(content['colors'][color])
            result['member_sizes'][identity] = list(content['member_sizes'][old['orb_preset_id']])
            result['member_pins'].append({'orb_preset_id': identity, 'revision': digest(encode(manifest)),
                                          'manifest': manifest})
    return result


def migrate(root):
    root = Path(root).resolve()
    report_path = inside(root, root / REPORT)
    if report_path.exists():
        return json.loads(report_path.read_bytes())
    catalogue = {item['id']: item for item in json.loads((root / 'orb_editor/collection_types.json').read_bytes())}
    headers, preferred = {}, {}
    for path in sorted((root / 'orb_presets').glob('*/preset.json')):
        inside(root, path)
        header = json.loads(path.read_bytes())
        current = path.parent / 'revisions' / (header['current_revision'] + '.json')
        data = inside(root, current).read_bytes()
        if digest(data) != header['current_revision']:
            raise ValueError('Invalid current orb revision')
        content = json.loads(data)['content']
        preferred[header['id']] = palette_ids(content['orb_presets'][0])[0]
        headers[header['id']] = (path, header)
    outputs, new_headers, originals, mappings = {}, {}, [], {}
    def stage(path, data):
        inside(root, path)
        if path in outputs and outputs[path] != data:
            raise ValueError('Conflicting migrated content')
        if path.exists() and path.read_bytes() != data:
            raise ValueError('Migration would overwrite saved content: ' + str(path))
        outputs[path] = data
    for identity, (header_path, header) in headers.items():
        mapping = {}
        paths = sorted((header_path.parent / 'revisions').glob('*.json'),
                       key=lambda path: (path.stem == header['current_revision'], path.name))
        for path in paths:
            original = inside(root, path).read_bytes()
            if digest(original) != path.stem:
                raise ValueError('Altered orb revision')
            manifest = json.loads(original)
            content = manifest['content']
            converted = convert_orbs(content['orb_presets'][0], content['colors'], preferred[identity])
            mapping[path.stem] = []
            for orb in converted:
                updated = owned_manifest(orb, content['colors'], content['seed_policy'])
                validate_collection(updated['content'], catalogue)
                data = encode(updated)
                revision = digest(data)
                folder = root / 'orb_presets' / orb['orb_preset_id']
                stage(folder / 'revisions' / (revision + '.json'), data)
                new_headers[folder / 'preset.json'] = {**header, 'id': orb['orb_preset_id'],
                                                     'name': orb['name'], 'current_revision': revision}
                license_path = header_path.parent / 'attribution/LICENSE.PixelPlanets'
                if license_path.exists():
                    stage(folder / 'attribution/LICENSE.PixelPlanets', license_path.read_bytes())
                mapping[path.stem].append({'id': orb['orb_preset_id'], 'revision': revision})
            if path not in outputs:
                originals.append((path, header_path.parent / 'legacy_frame_revisions' / path.name, original))
        mappings[identity] = mapping
    for header_path in sorted((root / 'orb_collections').glob('*/preset.json')):
        header = json.loads(inside(root, header_path).read_bytes())
        for path in sorted((header_path.parent / 'revisions').glob('*.json')):
            original = inside(root, path).read_bytes()
            if digest(original) != path.stem:
                raise ValueError('Altered collection revision')
            manifest = json.loads(original)
            manifest['content'] = convert_collection(manifest['content'], preferred)
            validate_collection(manifest['content'], catalogue)
            data = encode(manifest)
            revision = digest(data)
            stage(path.parent / (revision + '.json'), data)
            if path.stem == header['current_revision']:
                new_headers[header_path] = {**header, 'current_revision': revision}
            if path not in outputs:
                originals.append((path, header_path.parent / 'legacy_frame_revisions' / path.name, original))
    bundle_path = inside(root, root / 'orb_editor/defaults/orb_collection.json')
    original_bundle = bundle_path.read_bytes()
    bundle = json.loads(original_bundle)
    bundle['content'] = convert_collection(bundle['content'], preferred)
    validate_collection(bundle['content'], catalogue, allow_incomplete=False)
    for path, backup, original in originals:
        inside(root, backup)
        if backup.exists() and backup.read_bytes() != original:
            raise ValueError('Conflicting original revision backup')
    bundle_backup = root / 'backfolder/visual_preset_migration/orb_collection.json'
    if bundle_backup.exists():
        previous = json.loads(inside(root, bundle_backup).read_bytes())
        if convert_collection(previous['content'], preferred) != bundle['content']:
            raise ValueError('Conflicting bundled collection backup')
    else:
        stage(bundle_backup, original_bundle)
    report = {'original_orbs': len(headers), 'migrated_orbs': len({p.parent.name for p in new_headers if p.parent.parent.name == 'orb_presets'}),
              'preserved_revisions': len(originals), 'orb_revision_maps': mappings}
    for path, data in outputs.items():
        write(path, data)
    for path, header in new_headers.items():
        write(inside(root, path), encode(header))
    for path, backup, original in originals:
        backup.parent.mkdir(parents=True, exist_ok=True)
        inside(root, path).replace(inside(root, backup))
    write(bundle_path, json.dumps(bundle, indent=2).encode() + b'\n')
    write(report_path, json.dumps(report, indent=2).encode() + b'\n')
    return report


if __name__ == '__main__':
    result = migrate(Path(__file__).resolve().parent)
    print(json.dumps({key: value for key, value in result.items() if key != 'orb_revision_maps'}, indent=2))
