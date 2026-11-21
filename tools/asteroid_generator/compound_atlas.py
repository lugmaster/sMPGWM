"""Build static double and L-shaped triple asteroids from a generated atlas."""

import argparse
import json
import math
from pathlib import Path, PureWindowsPath
import random
import sys
import tempfile

try:
    from PIL import Image
except ImportError:
    if sys.version_info[:2] == (3, 13):
        sys.path.insert(0, str(Path(__file__).resolve().parent / 'python_deps'))
    from PIL import Image

from compound_geometry import compose_frames


MAX_PIXELS = 16_777_216
MAX_DIMENSION = 8192
MAX_FRAMES = 4096
SHAPE_CELLS = {
    'horizontal': [[0, 0], [1, 0]],
    'vertical': [[0, 0], [0, 1]],
    'top_left': [[0, 0], [1, 0], [0, 1]],
    'top_right': [[1, 0], [0, 0], [1, 1]],
    'bottom_left': [[0, 1], [1, 1], [0, 0]],
    'bottom_right': [[1, 1], [0, 1], [1, 0]],
}


def _integer(value, name, minimum=0, maximum=MAX_DIMENSION):
    if type(value) is not int or not minimum <= value <= maximum:
        raise ValueError(f'{name} must be an integer from {minimum} to {maximum}.')
    return value


def _source_paths(source):
    source = Path(source).resolve()
    if source.is_dir():
        return source / 'atlas.json', None
    if source.suffix.lower() == '.json':
        return source, None
    if source.suffix.lower() == '.png':
        return source.with_suffix('.json'), source
    raise ValueError('Source must be a generated batch directory, atlas.json, or atlas.png.')


def _read_source(source):
    path, requested_image = _source_paths(source)
    if path.stat().st_size > 64 * 1024 * 1024:
        raise ValueError('Source frame map is too large.')
    data = json.loads(path.read_text(encoding='utf-8'))
    if (type(data) is not dict or type(data.get('schema_version')) is not int
            or data['schema_version'] not in (1, 2) or data.get('kind')):
        raise ValueError('Expected a generated asteroid atlas with schema 1 or 2.')
    image_name = data.get('image')
    if (type(image_name) is not str or not image_name or '\\' in image_name
            or PureWindowsPath(image_name).drive or Path(image_name).is_absolute()
            or '..' in Path(image_name).parts):
        raise ValueError('Source image must be a relative PNG inside the batch directory.')
    image_path = (path.parent / image_name).resolve()
    if (not image_path.is_relative_to(path.parent) or image_path.suffix.lower() != '.png'
            or (requested_image is not None and image_path != requested_image)):
        raise ValueError('Source image does not match the frame map.')
    width = _integer(data.get('width'), 'atlas width', 1)
    height = _integer(data.get('height'), 'atlas height', 1)
    if width * height > MAX_PIXELS:
        raise ValueError('Source atlas exceeds 16 megapixels.')
    cell_width = _integer(data.get('frame_size') if data['schema_version'] == 1
                          else data.get('frame_width'), 'frame width', 1, 256)
    cell_height = _integer(data.get('frame_size') if data['schema_version'] == 1
                           else data.get('frame_height'), 'frame height', 1, 256)
    frames = data.get('frames')
    if type(frames) is not list or not 1 <= len(frames) <= MAX_FRAMES:
        raise ValueError('Source must contain 1 to 4096 frames.')
    if data.get('frame_count') != len(frames):
        raise ValueError('Source frame count does not match its frame map.')
    groups = {}
    rectangles = set()
    for frame in frames:
        if type(frame) is not dict:
            raise ValueError('Each source frame must be an object.')
        variant = frame.get('variant')
        identity = frame.get('material_id', variant)
        family = frame.get('source_family', identity)
        if any(type(value) is not str or not value for value in (variant, identity, family)):
            raise ValueError('Source frames need nonempty variant and material identifiers.')
        asteroid = _integer(frame.get('asteroid_index'), 'asteroid index', 0, MAX_FRAMES)
        index = _integer(frame.get('frame_index'), 'animation frame index', 0, 63)
        x = _integer(frame.get('x'), 'frame x')
        y = _integer(frame.get('y'), 'frame y')
        if (frame.get('width') != cell_width or frame.get('height') != cell_height
                or x % cell_width or y % cell_height
                or x + cell_width > width or y + cell_height > height):
            raise ValueError('Source frame rectangle does not match its grid or image bounds.')
        if (x, y) in rectangles:
            raise ValueError('Source frame rectangles overlap.')
        rectangles.add((x, y))
        group = groups.setdefault(identity, {'variant': variant, 'source_family': family, 'asteroids': {}})
        if (variant, family) != (group['variant'], group['source_family']):
            raise ValueError('Frames of one material must have the same variant and source family.')
        sequence = group['asteroids'].setdefault(asteroid, {})
        if index in sequence:
            raise ValueError('Duplicate source asteroid animation frame.')
        sequence[index] = (x, y, x + cell_width, y + cell_height)
    with Image.open(image_path) as image:
        if image.size != (width, height) or getattr(image, 'n_frames', 1) != 1:
            raise ValueError('Source PNG dimensions or animation do not match the frame map.')
        atlas = image.convert('RGBA')
    return path, atlas, groups, cell_width, cell_height


def _make_compounds(groups, seed, frame_count):
    compounds = []
    def group_order(identity):
        family = groups[identity]['source_family']
        return (0 if identity == 'plain' else 1 if family.startswith('Ore') else 2), identity

    for identity in sorted(groups, key=group_order):
        group = groups[identity]
        candidates = sorted((asteroid, frame) for asteroid, sequence in group['asteroids'].items()
                            for frame in sequence)
        rng = random.Random(f'{seed}:{identity}')
        if len(candidates) < 3:
            raise ValueError(f'{group["variant"]}: need at least 3 distinct source frames; found {len(candidates)}. '
                             'Generate more frames first; duplicate selections are not allowed.')
        pool = rng.sample(candidates, 3)
        orientations = ['horizontal', 'vertical', rng.choice(('horizontal', 'vertical'))]
        rng.shuffle(orientations)
        shapes = [*orientations, *rng.sample(list(SHAPE_CELLS)[2:], 2)]
        members = ([pool[0], pool[1]], [pool[0], pool[2]], [pool[1], pool[2]], pool, pool)
        for shape, indices in zip(shapes, members):
            compounds.append({
                'id': len(compounds), 'kind': 'double' if len(indices) == 2 else 'triple',
                'shape': shape, 'variant': group['variant'], 'material_id': identity,
                'source_family': group['source_family'],
                'source_frames': [{'asteroid_index': asteroid, 'frame_index': frame} for asteroid, frame in indices],
                'occupied_cells': SHAPE_CELLS[shape], 'frame_count': frame_count,
            })
    return compounds


def _pack(compounds, cell_width, cell_height, frame_count, columns):
    if len(compounds) * frame_count > MAX_FRAMES:
        raise ValueError('Compound output exceeds 4096 images.')
    reserved = sum((2 if item['kind'] == 'double' else 4) * frame_count for item in compounds)
    columns = columns or max(2, math.ceil(math.sqrt(reserved * cell_height / cell_width)))
    if columns < 2 or columns * cell_width > MAX_DIMENSION:
        raise ValueError('Atlas columns must allow at least two cells and stay within 8192 pixels.')
    max_rows = min(MAX_DIMENSION // cell_height, MAX_PIXELS // (columns * cell_width * cell_height))
    rows = []
    frames = []
    for compound in compounds:
        cells = compound['occupied_cells']
        w = max(cell[0] for cell in cells) + 1
        h = max(cell[1] for cell in cells) + 1
        mask = (1 << w) - 1
        for index in range(frame_count):
            position = None
            for y in range(min(len(rows) + 1, max_rows - h + 1)):
                for x in range(columns - w + 1):
                    shifted = mask << x
                    if all(row >= len(rows) or not rows[row] & shifted for row in range(y, y + h)):
                        position = x, y
                        break
                if position is not None:
                    break
            if position is None:
                raise ValueError('Compound atlas exceeds 8192 pixels per side or 16 megapixels; reduce the source batch.')
            x, y = position
            while len(rows) < y + h:
                rows.append(0)
            for row in range(y, y + h):
                rows[row] |= mask << x
            frames.append({
                'compound_id': compound['id'], 'frame_index': index,
                'x': x * cell_width, 'y': y * cell_height,
                'width': w * cell_width, 'height': h * cell_height,
                'occupied_cells': [[x + cx, y + cy] for cx, cy in cells],
            })
    return columns, len(rows), frames


def build_compound_atlas(source, output_dir=None, seed=0, columns=0, seam_blur=1.5,
                         overlap=0.12):
    _integer(seed, 'seed', 0, 2**63 - 1)
    _integer(columns, 'columns', 0, MAX_DIMENSION)
    for value, name, low, high in ((seam_blur, 'seam_blur', 0, 8), (overlap, 'overlap', 0, 0.5)):
        if type(value) not in (int, float) or not math.isfinite(value) or not low <= value <= high:
            raise ValueError(f'{name} must be a finite number from {low} to {high}.')
    if overlap == 0:
        raise ValueError('overlap must be greater than zero.')
    source_path, source_image, groups, cell_width, cell_height = _read_source(source)
    frame_count = 1
    output = Path(output_dir).resolve() if output_dir else source_path.parent / 'compounds' / f'seed-{seed}'
    try:
        if output.exists():
            raise FileExistsError(f'Output already exists: {output}. Choose a new --output directory or seed.')
        compounds = _make_compounds(groups, seed, frame_count)
        columns, rows, frames = _pack(compounds, cell_width, cell_height, frame_count, columns)
        metadata = {
            'schema_version': 1, 'kind': 'compound_asteroid_atlas', 'image': 'atlas.png',
            'source_atlas': str(source_path), 'seed': seed, 'seam_blur': seam_blur,
            'overlap': overlap,
            'gridcell_width': cell_width, 'gridcell_height': cell_height,
            'columns': columns, 'rows': rows, 'width': columns * cell_width, 'height': rows * cell_height,
            'frame_count': len(frames), 'animated': False,
            'variant_count': len(groups), 'compound_count': len(compounds),
            'compounds': compounds, 'frames': frames,
        }
        with Image.new('RGBA', (metadata['width'], metadata['height'])) as atlas:
            for compound in compounds:
                sequences = []
                for source_frame in compound['source_frames']:
                    sequence = groups[compound['material_id']]['asteroids'][source_frame['asteroid_index']]
                    sequences.append([source_image.crop(sequence[source_frame['frame_index']])])
                try:
                    images, offsets = compose_frames(sequences, compound['shape'], seam_blur, overlap)
                    compound['source_offsets'] = offsets
                    for index, image in enumerate(images):
                        frame = frames[compound['id'] * frame_count + index]
                        if image.size != (frame['width'], frame['height']):
                            raise ValueError('Composite dimensions do not match its occupied cells.')
                        atlas.paste(image, (frame['x'], frame['y']))
                        image.close()
                except ValueError as error:
                    raise ValueError(f'{compound["variant"]} {compound["kind"]} {compound["id"]}: {error}') from error
                finally:
                    for sequence in sequences:
                        for image in sequence:
                            image.close()
            output.parent.mkdir(parents=True, exist_ok=True)
            with tempfile.TemporaryDirectory(prefix='.compound-', dir=output.parent) as temporary:
                staging = Path(temporary)
                atlas.save(staging / 'atlas.png')
                (staging / 'atlas.json').write_text(json.dumps(metadata, indent=2) + '\n', encoding='utf-8')
                if output.exists():
                    raise FileExistsError(f'Output already exists: {output}')
                staging.rename(output)
        return metadata
    finally:
        source_image.close()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source', help='Generated batch directory, atlas.json, or atlas.png.')
    parser.add_argument('--output', type=Path, help='New output directory; existing directories are never overwritten.')
    parser.add_argument('--seed', type=int, default=0)
    parser.add_argument('--columns', type=int, default=0, help='Atlas grid columns; 0 chooses automatically.')
    parser.add_argument('--seam-blur', type=float, default=1.5, help='Internal seam blur radius in pixels (0 to 8).')
    parser.add_argument('--overlap', type=float, default=0.12, help='Minimum shared opaque area as a fraction (0 to 0.5).')
    args = parser.parse_args()
    try:
        result = build_compound_atlas(args.source, args.output, args.seed, args.columns,
                                      args.seam_blur, args.overlap)
    except (ValueError, OSError) as error:
        parser.exit(1, f'Error: {error}\n')
    source_path, _ = _source_paths(args.source)
    output = args.output.resolve() if args.output else source_path.parent / 'compounds' / f'seed-{args.seed}'
    print(f'Created {result["compound_count"]} compounds, {result["frame_count"]} frames: {output / "atlas.png"}')


if __name__ == '__main__':
    main()
