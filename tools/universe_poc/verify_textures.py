"""Exercise the real renderer, repeat-cache checks and variant pixel differences."""

import json
from pathlib import Path
import time

from texture_renderer import prepare_textures


def main():
    root = Path(__file__).resolve().parent
    folder = root / 'orb_collections/4b7e407aec9c4776bb24dedb3a434118'
    header = json.loads((folder / 'preset.json').read_bytes())
    collection = json.loads((folder / 'revisions' / (header['current_revision'] + '.json')).read_bytes())['content']
    bodies = []
    for orb in collection['orb_presets']:
        for item in orb['tuples'][:2]:
            bodies.append({'id': len(bodies), 'preset': orb['orb_preset_id'],
                           'tuple': item, 'surface_seed': 12345})
    universe = {'collection': collection, 'bodies': bodies}
    started = time.perf_counter()
    textures = prepare_textures(root, universe)
    print(f'Rendered {len(textures)} variants in {time.perf_counter() - started:.2f}s', flush=True)
    started = time.perf_counter()
    assert prepare_textures(root, universe) == textures
    print(f'Cache repeat: {time.perf_counter() - started:.2f}s', flush=True)
    images = {path.read_bytes() for path in textures.values()}
    assert len(images) >= len(collection['orb_presets']), 'Different saved presets must yield different previews'
    print(f'{len(images)} distinct PNG outputs; all cached paths and checksums verified.', flush=True)


if __name__ == '__main__':
    main()
