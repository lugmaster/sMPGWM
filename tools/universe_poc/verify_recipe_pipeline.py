"""Explicit local GPU smoke check for seeded recipe worlds and cache reuse."""

import json
from pathlib import Path
import uuid

from preset_store import encode
from recipe_generate import generate_recipe_universe
from recipe_service import RecipeService, DEFAULT_COLLECTION_ID, DEFAULT_UNIVERSE_ID


def main():
    application = Path(__file__).resolve().parent
    root = application / 'workspace/recipe_verification' / uuid.uuid4().hex[:12]
    root.mkdir(parents=True)
    config = json.loads((application / 'config.json').read_bytes())
    (root / 'config.json').write_bytes(encode(config))
    service = RecipeService(root, config)
    collection = service.load_collection(DEFAULT_COLLECTION_ID)
    universe = service.load_universe(DEFAULT_UNIVERSE_ID)
    universe['content']['layout_count'] = 1
    universe['content']['preview']['scale_divisor'] = 50
    saved = service.save_universe('Verification', universe['content'], DEFAULT_UNIVERSE_ID, save_as=True)
    revision = saved['revision']
    print('Verification directory: ' + str(root), flush=True)
    def run(seed, selected_revision):
        return generate_recipe_universe(root, DEFAULT_COLLECTION_ID, collection['revision'],
                                        saved['id'], selected_revision, seed,
                                        progress=lambda message: print(message, flush=True))
    first = run(20261120, revision)
    assert run(20261120, revision) == first
    universe['content']['size_sets']['small']['moon_diameter_world'] += 10
    other_revision = service.universes.save(saved['id'], 'Verification alternate sizes', universe['content'])
    alternate = run(20261120, other_revision)
    records = [json.loads(path.read_bytes()) for path in (root / 'diagnostics/universe_jobs').glob('*/timings.json')]
    assert any(record['gpu_captures'] > 0 for record in records)
    assert any(record['gpu_captures'] == 0 and record['source_cache_hits'] > 0 for record in records)
    changed_seed = run(20261121, revision)
    first_sources = {name: sha for name, sha in first['manifest']['outputs'].items() if name.endswith('-source.png')}
    changed_sources = {name: sha for name, sha in changed_seed['manifest']['outputs'].items() if name.endswith('-source.png')}
    assert set(first_sources.values()) != set(changed_sources.values())
    summary = {'root': str(root), 'cold': first['export_relative_path'], 'alternate_sizes': alternate['export_relative_path'],
               'changed_seed': changed_seed['export_relative_path']}
    (root / 'verification.json').write_bytes(encode(summary))
    print(json.dumps(summary), flush=True)


if __name__ == '__main__':
    main()

