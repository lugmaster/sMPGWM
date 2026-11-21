"""Deterministic cell packing with lossless rotations of L-shaped compounds."""

import math


MAX_PIXELS = 16_777_216
MAX_DIMENSION = 8192
MAX_FRAMES = 4096


def _variants(compound, square, reserve_rectangle=False):
    cells = [tuple(cell) for cell in compound['occupied_cells']]
    width = max(x for x, _ in cells) + 1
    height = max(y for _, y in cells) + 1
    rotations = (0,)
    if compound['kind'] == 'triple' and not reserve_rectangle:
        rotations = (0, 90, 180, 270) if square else (0, 180)
    variants = []
    for rotation in range(0, 360, 90):
        if rotation in rotations:
            masks = [(1 << width) - 1 if reserve_rectangle else 0 for _ in range(height)]
            if not reserve_rectangle:
                for x, y in cells:
                    masks[y] |= 1 << x
            variants.append((rotation, width, height, tuple(cells), tuple(masks)))
        cells = [(height - 1 - y, x) for x, y in cells]
        width, height = height, width
    return variants


def _pack_width(compounds, cell_width, cell_height, frame_count, columns,
                order, reserve_rectangle, check_cancel):
    max_rows = min(MAX_DIMENSION // cell_height, MAX_PIXELS // (columns * cell_width * cell_height))
    rows = []
    frames = [None] * (len(compounds) * frame_count)
    first_rows = {}
    for ordinal in order:
        if check_cancel:
            check_cancel()
        compound = compounds[ordinal]
        variants = _variants(compound, cell_width == cell_height, reserve_rectangle)
        signature = tuple(sorted((v[1], v[2], v[4]) for v in variants))
        for index in range(frame_count):
            position = None
            for y in range(first_rows.get(signature, 0), min(len(rows) + 1, max_rows)):
                if check_cancel:
                    check_cancel()
                for x in range(columns):
                    for rotation, width, height, cells, masks in variants:
                        if x + width > columns or y + height > max_rows:
                            continue
                        if all(y + dy >= len(rows) or not rows[y + dy] & (mask << x)
                               for dy, mask in enumerate(masks)):
                            position = x, y, rotation, width, height, cells, masks
                            break
                    if position is not None:
                        break
                if position is not None:
                    break
            if position is None:
                return None
            x, y, rotation, width, height, cells, masks = position
            first_rows[signature] = y
            while len(rows) < y + height:
                rows.append(0)
            for dy, mask in enumerate(masks):
                rows[y + dy] |= mask << x
            frames[ordinal * frame_count + index] = {
                'compound_id': compound['id'], 'frame_index': index,
                'x': x * cell_width, 'y': y * cell_height,
                'width': width * cell_width, 'height': height * cell_height,
                'rotation_degrees': rotation,
                'local_occupied_cells': [list(cell) for cell in cells],
                'occupied_cells': [[x + cx, y + cy] for cx, cy in cells],
            }
    return columns, len(rows), frames


def pack_compounds(compounds, cell_width, cell_height, frame_count, columns, check_cancel=None):
    if type(frame_count) is not int or not 1 <= len(compounds) * frame_count <= MAX_FRAMES:
        raise ValueError('Compound output must contain 1 to 4096 images.')
    occupied = sum(len(item['occupied_cells']) * frame_count for item in compounds)
    reserved = sum((2 if item['kind'] == 'double' else 4) * frame_count for item in compounds)
    old_columns = max(2, math.ceil(math.sqrt(reserved * cell_height / cell_width)))
    max_columns = MAX_DIMENSION // cell_width
    if columns and (columns < 2 or columns > max_columns):
        raise ValueError('Atlas columns must allow at least two cells and stay within 8192 pixels.')
    if columns:
        widths = [columns]
    else:
        target = max(2, math.ceil(math.sqrt(occupied * cell_height / cell_width)))
        widths = sorted({old_columns, *range(max(2, target - 3), target + 4)})
        widths = [width for width in widths if width <= max_columns]
    original_order = list(range(len(compounds)))
    triples_first = sorted(original_order, key=lambda i: (compounds[i]['kind'] != 'triple', i))
    orders = [triples_first, original_order]
    for first_double in ('vertical', 'horizontal'):
        order = sorted(original_order, key=lambda i: (
            compounds[i]['kind'] != 'triple',
            compounds[i]['kind'] == 'double' and compounds[i]['shape'] != first_double, i))
        if order not in orders:
            orders.append(order)
    best = None
    best_score = None
    for width in widths:
        trials = [(order, False) for order in orders]
        if width == (columns or old_columns):
            trials.append((original_order, True))
        for order, reserve_rectangle in trials:
            candidate = _pack_width(compounds, cell_width, cell_height, frame_count, width,
                                    order, reserve_rectangle, check_cancel)
            if candidate is None:
                continue
            _, height, frames = candidate
            score = (width * height, abs(width * cell_width - height * cell_height),
                     sum(frame['rotation_degrees'] != 0 for frame in frames), width)
            if best_score is None or score < best_score:
                best, best_score = candidate, score
    if best is None:
        raise ValueError('Compound atlas exceeds 8192 pixels per side or 16 megapixels; reduce the source batch.')
    return best
