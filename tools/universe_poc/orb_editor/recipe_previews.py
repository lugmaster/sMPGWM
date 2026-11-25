"""Optional owned samples, always checked against the exact saved recipe."""

from copy import deepcopy
from pathlib import Path
import re

from .preset_store import digest, encode
from .recipe_renderer import resolve_recipe


def matching_sample(sample, content, fallback_seed=None):
    seed = sample.get('preview_world_seed', fallback_seed)
    if type(seed) is not int or not 0 <= seed < 2**53:
        return None
    frame = sample['frame_index']
    if type(frame) is not int or not 0 <= frame < 9:
        return None
    orb = next((item for item in content['orb_presets']
                if item['orb_preset_id'] == sample['orb_preset_id']), None)
    color = content['colors'].get(sample['color_preset_id'])
    if orb is None or color is None or {'frame_index': frame, 'color_preset_id': color['color_preset_id']} not in orb['tuples']:
        return None
    definition = sample['resolved_construction']
    if (definition['recipe'] != resolve_recipe(orb, color, seed)
            or definition['provenance'] != orb['provenance']
            or definition['frame_index'] != frame or definition['phase'] != frame / 9
            or definition['source_resolution'] != 4096
            or digest(encode(definition)) != sample['source_id']):
        return None
    if not isinstance(sample.get('source_sha256'), str) or not re.fullmatch(r'[a-f0-9]{64}', sample['source_sha256']):
        return None
    return {**deepcopy(sample), 'preview_world_seed': seed}


def attach_previews(store, saved, url_prefix):
    saved['previews'] = []
    try:
        manifest = store.preview_manifest(saved['id'])
        if manifest is not None:
            for sample in manifest['samples']:
                matching = matching_sample(sample, saved['content'], manifest.get('preview_world_seed'))
                if matching is not None:
                    matching['thumbnail_url'] = f'{url_prefix}/{saved["id"]}/previews/{sample["file"]}'
                    saved['previews'].append(matching)
    except (OSError, ValueError, KeyError, TypeError) as error:
        saved['previews'] = []
        saved['preview_error'] = str(error)
    return saved


def preview_asset(store, identity, relative):
    manifest = store.preview_manifest(identity)
    if manifest is not None:
        for sample in manifest['samples']:
            if relative == 'previews/' + sample['file']:
                return store.path(identity, relative)
    raise FileNotFoundError('Unknown orb preview asset')


def retain_job_previews(root, store, saved, jobs):
    """Preserve accepted samples only; stale jobs and Save As identities cannot match."""
    root = Path(root).resolve()
    content = saved['content']
    orbs = {orb['orb_preset_id']: orb for orb in content['orb_presets']}
    samples = []
    for job in jobs:
        if job.get('status') != 'complete':
            continue
        orb = orbs.get(job.get('orb_preset_id'))
        color = content['colors'].get(job.get('color_preset_id'))
        if orb is None or color is None:
            continue
        try:
            seed = job['preview_world_seed']
            if type(seed) is not int or not 0 <= seed < 2**53:
                continue
            if job['recipe'] != resolve_recipe(orb, color, seed) or job['provenance'] != orb['provenance']:
                continue
            if not re.fullmatch(r'[a-f0-9]{32}', job['id']):
                continue
            folder = root / 'workspace/orb_drafts' / job['id']
            if folder.resolve() != folder:
                continue
            for item in orb['tuples']:
                if item['color_preset_id'] != color['color_preset_id']:
                    continue
                frame = item['frame_index']
                relative = f'frame_{frame + 1:02d}/thumbnail.png'
                source_relative = f'frame_{frame + 1:02d}/source.png'
                path, source = folder / relative, folder / source_relative
                if path.resolve() != path or source.resolve() != source:
                    continue
                data = path.read_bytes()
                checksum = digest(data)
                if checksum != job['files'][relative] or digest(source.read_bytes()) != job['files'][source_relative]:
                    continue
                definition = {'recipe': job['recipe'], 'frame_index': frame, 'phase': frame / 9,
                              'source_resolution': 4096, 'provenance': job['provenance'],
                              'rendering_method': job['rendering_method'], 'rendering_driver': job['rendering_driver']}
                source_id = digest(encode(definition))
                filename = digest(encode([orb['orb_preset_id'], source_id, checksum])) + '.png'
                sample = {'file': filename, 'sha256': checksum, 'preview_world_seed': seed,
                          'orb_preset_id': orb['orb_preset_id'], 'orb_preset_revision': orb['revision'],
                          'orb_preset_name': orb['name'], 'color_preset_id': color['color_preset_id'],
                          'color_name': color['name'], 'frame_index': frame, 'resolved_construction': definition,
                          'source_id': source_id, 'source_sha256': job['files'][source_relative]}
                samples.append((sample, data))
        except (OSError, ValueError, KeyError, TypeError):
            continue
    if samples:
        store.merge_previews(saved['id'], samples)


def copy_matching_previews(source_store, source_identity, destination_store, saved):
    """Copy immutable images into the destination, never changing the source library."""
    manifest = source_store.preview_manifest(source_identity)
    samples = []
    if manifest is not None:
        for sample in manifest['samples']:
            matching = matching_sample(sample, saved['content'], manifest.get('preview_world_seed'))
            if matching is not None:
                data = source_store.path(source_identity, 'previews/' + sample['file']).read_bytes()
                samples.append((matching, data))
    if samples:
        destination_store.merge_previews(saved['id'], samples)
