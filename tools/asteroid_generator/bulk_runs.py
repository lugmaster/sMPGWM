"""Seed admission and lightweight views for persisted groups of asteroid batches."""

from copy import deepcopy
import secrets

from batch_config import MAX_SEED, resolve_seeds


def seed_triples(seeds):
    if type(seeds) is not dict:
        return set()
    arrays = [seeds.get(kind) for kind in ('style', 'shape', 'spin')]
    if any(type(values) is not list for values in arrays):
        return set()
    if not arrays[0] or len({len(values) for values in arrays}) != 1:
        return set()
    if any(type(value) is not int or not 0 <= value <= MAX_SEED
           for values in arrays for value in values):
        return set()
    return set(zip(*arrays))


def unique_batch(config, material_count, used_triples):
    for _ in range(1024):
        candidate = dict(config)
        for kind in ('style', 'shape', 'spin'):
            candidate[kind + '_seed'] = secrets.randbelow(MAX_SEED + 1)
        effective, seeds = resolve_seeds(candidate, material_count)
        triples = seed_triples(seeds)
        if len(triples) == effective['asteroid_count'] and triples.isdisjoint(used_triples):
            used_triples.update(triples)
            return effective, seeds
    raise ValueError('Unable to allocate unique asteroid seed combinations; try again.')


def compact_job(job):
    result = {}
    for key, value in job.items():
        if key == 'log':
            continue
        if key in ('result', 'compound_result') and isinstance(value, dict):
            value = {name: item for name, item in value.items()
                     if name not in ('frames', 'compounds', 'settings', 'material_preset')}
        result[key] = deepcopy(value)
    return result


def summarize_run(run_id, jobs, active_job_id=None):
    ordered = sorted(jobs, key=lambda job: job['bulk_index'])
    counts = {status: 0 for status in ('completed', 'failed', 'cancelled', 'queued')}
    running = []
    for job in ordered:
        status = job['status']
        if status in counts:
            counts[status] += 1
        else:
            running.append(job['id'])
    if running or counts['queued']:
        status = 'running'
    elif counts['cancelled']:
        status = 'cancelled'
    elif counts['failed']:
        status = 'failed'
    else:
        status = 'completed'
    first = ordered[0]
    member_ids = {job['id'] for job in ordered}
    return {'id': run_id, 'status': status, 'total': len(ordered), **counts,
            'active_job_id': active_job_id if active_job_id in member_ids else None,
            'created_at': first['created_at'],
            'compound_seed': first['effective_config']['compound_seed'],
            'config': deepcopy(first['config'])}
