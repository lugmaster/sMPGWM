"""Explicit conversion and individual-orb extraction without rewriting history."""

import argparse
from copy import deepcopy
import json
from pathlib import Path
import uuid

from orb_model import SEED_POLICY, color_identity
from preset_store import PresetStore, digest, encode
from recipe_service import RecipeService, portable_settings


def propose(manifest, catalogue):
    colors, groups = {}, {}
    for entry in manifest['entries']:
        recipe = entry['recipe']
        scene = catalogue[entry['type']]
        construction = {key: deepcopy(recipe[key]) for key in
                        ('scene', 'layers', 'dither', 'rotation_radians', 'light_origin', 'palette_groups')}
        construction['source_resolution'] = 4096
        provenance = {key: recipe[key] for key in
                      ('engine_version', 'upstream_fingerprint', 'adapter_fingerprint', 'renderer_fingerprint')}
        color = {'format_version': 1, 'name': recipe.get('palette_label') or 'Imported palette',
                 'scene_type': entry['type'], 'slots': scene['slots'], 'palette_groups': scene['palette_groups'],
                 'rgba': recipe['colors']}
        identity = color_identity(color)
        color['color_preset_id'] = identity
        colors[identity] = color
        # Separate role/size cells prevent accidental expansion of legacy eligibility.
        key = digest(encode([construction, provenance, recipe['seed'], entry['role'], entry['size_category']]))
        if key not in groups:
            groups[key] = {'orb_preset_id': uuid.uuid4().hex, 'model_version': 2, 'name': '',
                           'scene_type': entry['type'], 'body_roles': [entry['role']],
                           'size_types': [entry['size_category']], 'construction': construction,
                           'provenance': provenance, 'seed_policy': SEED_POLICY, 'seed_salt': '', 'tuples': [],
                           'legacy_seed_for_review': recipe['seed']}
        item = {'frame_index': recipe['frame_number'] - 1, 'color_preset_id': identity}
        if item not in groups[key]['tuples']:
            groups[key]['tuples'].append(item)
    return {'acknowledge_new_world_surfaces': False, 'collection_name': '', 'universe_name': '',
            'collection': {'model_version': 2, 'seed_policy': SEED_POLICY,
                           'colors': colors, 'orb_presets': list(groups.values())},
            'universe': portable_settings(manifest['settings'])}


def publish(service, proposal):
    if proposal.get('acknowledge_new_world_surfaces') is not True:
        raise ValueError('Review the changed world-seeded behavior and set acknowledge_new_world_surfaces to true')
    content = deepcopy(proposal['collection'])
    for orb in content['orb_presets']:
        if not orb['name'].strip() or not orb['seed_salt'].strip():
            raise ValueError('Choose a semantic name and seed salt for every imported orb')
        orb.pop('legacy_seed_for_review', None)
    # Validate both before publishing either library.
    content = service.normalize_collection(content)
    service.validate_universe(proposal['universe'])
    if not proposal['collection_name'].strip() or not proposal['universe_name'].strip():
        raise ValueError('Name both independent libraries')
    return {'collection': service.save_collection(proposal['collection_name'], content),
            'universe': service.save_universe(proposal['universe_name'], proposal['universe'])}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', type=Path, default=Path(__file__).resolve().parent)
    parser.add_argument('--preset')
    parser.add_argument('--revision')
    parser.add_argument('--review', type=Path)
    parser.add_argument('--publish', action='store_true')
    parser.add_argument('--extract-collection', help='Extract one member from an exact saved collection revision')
    parser.add_argument('--orb', help='Semantic member ID to extract, preserving its identity and salt')
    parser.add_argument('--select-revision', action='store_true',
                        help='Explicitly make the extracted revision current when its ID already exists')
    args = parser.parse_args()
    if args.extract_collection:
        if args.preset or args.publish or not args.revision or not args.orb:
            parser.error('Extraction requires --extract-collection, --revision and --orb, without --preset or --publish')
    elif args.select_revision or args.orb:
        parser.error('--orb and --select-revision require --extract-collection')
    elif args.review is None:
        parser.error('--review is required for format-one conversion')
    service = RecipeService(args.root, json.loads((args.root / 'config.json').read_bytes()))
    if args.extract_collection:
        result = service.extract_orb(args.extract_collection, args.revision, args.orb,
                                     select_revision=args.select_revision)
        if result.get('draft'):
            if args.review is None:
                parser.error('This historical member is incomplete. Specify --review to preserve it as an unpublished draft.')
            with args.review.open('x', encoding='utf-8') as output:
                json.dump(result, output, indent=2)
            print('Recovered unpublished draft; excluded from the orb library:', args.review)
        else:
            print(json.dumps({key: result[key] for key in ('id', 'revision', 'imported', 'current_changed', 'requires_selection')
                              if key in result}, indent=2))
    elif args.publish:
        result = publish(service, json.loads(args.review.read_bytes()))
        print(json.dumps({kind: {'id': item['id'], 'revision': item['revision'],
                                'readiness': item.get('readiness')} for kind, item in result.items()}, indent=2))
    else:
        if not args.preset:
            parser.error('--preset is required to prepare a conversion')
        manifest = PresetStore(args.root / 'presets').load(args.preset, args.revision)
        with args.review.open('x', encoding='utf-8') as output:
            json.dump(propose(manifest, service.catalogue), output, indent=2)
        print('Review names, seed salts, eligibility and new surface behavior in', args.review)


if __name__ == '__main__':
    main()
