"""Join animated asteroid sprites without rescaling or blurring their silhouettes."""

import math

from PIL import Image, ImageChops, ImageFilter


def _overlap_count(first, first_offset, second, second_offset):
    width, height = first.size
    left = max(first_offset[0], second_offset[0])
    top = max(first_offset[1], second_offset[1])
    right = min(first_offset[0] + width, second_offset[0] + width)
    bottom = min(first_offset[1] + height, second_offset[1] + height)
    if left >= right or top >= bottom:
        return 0
    first_crop = first.crop((left - first_offset[0], top - first_offset[1],
                             right - first_offset[0], bottom - first_offset[1]))
    second_crop = second.crop((left - second_offset[0], top - second_offset[1],
                               right - second_offset[0], bottom - second_offset[1]))
    return ImageChops.multiply(first_crop, second_crop).histogram()[255]


def _visible_in_cell(mask, offset, cell):
    left = max(0, cell[0] - offset[0])
    top = max(0, cell[1] - offset[1])
    right = min(mask.width, cell[2] - offset[0])
    bottom = min(mask.height, cell[3] - offset[1])
    return left < right and top < bottom and mask.crop((left, top, right, bottom)).getbbox() is not None


def _layout(shape, width, height):
    if shape == 'horizontal':
        return (2 * width, height), [[0, 0], [width, 0]], [(-1, 0)]
    if shape == 'vertical':
        return (width, 2 * height), [[0, 0], [0, height]], [(0, -1)]
    if shape not in ('top_left', 'top_right', 'bottom_left', 'bottom_right'):
        raise ValueError('Unknown compound shape.')
    x = width if shape.endswith('right') else 0
    y = height if shape.startswith('bottom') else 0
    return ((2 * width, 2 * height), [[x, y], [width - x, y], [x, height - y]],
            [(1 if x else -1, 0), (0, 1 if y else -1)])


def _aligned_offsets(bounds, cells, directions, width, height):
    offsets = [cell[:] for cell in cells]
    pivot = bounds[0]
    for direction in directions:
        axis = 0 if direction[0] else 1
        extent = width if axis == 0 else height
        edge = pivot[axis] if direction[axis] > 0 else pivot[axis + 2]
        offsets[0][axis] += -edge if direction[axis] > 0 else extent - edge
    for index, direction in enumerate(directions, start=1):
        axis = 0 if direction[0] else 1
        other = 1 - axis
        extent = width if axis == 0 else height
        other_extent = height if axis == 0 else width
        bound = bounds[index]
        edge = bound[axis + 2] if direction[axis] > 0 else bound[axis]
        offsets[index][axis] += extent - edge if direction[axis] > 0 else -edge
        center = offsets[0][other] + (pivot[other] + pivot[other + 2]) / 2
        centered = round(center - (bound[other] + bound[other + 2]) / 2)
        offsets[index][other] = max(cells[index][other] - bound[other],
                                     min(centered, cells[index][other] + other_extent - bound[other + 2]))
    return offsets


def _find_offsets(masks, counts, bounds, initial_offsets, cells, directions, overlap, canvas_size, check_cancel=None):
    width, height = masks[0][0].size
    frame_count = len(masks[0])
    offsets = [offset[:] for offset in initial_offsets]
    for index, direction in enumerate(directions, start=1):
        initial = offsets[index][:]
        origin = cells[index]
        cell = (origin[0], origin[1], origin[0] + width, origin[1] + height)
        travel = width if direction[0] else height
        thresholds = [max(1, math.ceil(min(counts[0][frame], counts[index][frame]) * overlap))
                      for frame in range(frame_count)]
        for distance in range(1, travel):
            if check_cancel:
                check_cancel()
            candidate = [initial[0] + direction[0] * distance, initial[1] + direction[1] * distance]
            bound = bounds[index]
            if (candidate[0] + bound[0] < 0 or candidate[1] + bound[1] < 0
                    or candidate[0] + bound[2] > canvas_size[0] or candidate[1] + bound[3] > canvas_size[1]):
                continue
            fits = True
            for frame in range(frame_count):
                if (not _visible_in_cell(masks[index][frame], candidate, cell)
                        or _overlap_count(masks[0][frame], offsets[0], masks[index][frame], candidate)
                        < thresholds[frame]):
                    fits = False
                    break
            if fits:
                offsets[index] = candidate
                break
        else:
            return None
    return offsets


def _soften_seams(composite, masks, radius, seam_width=4):
    if radius == 0:
        return composite
    seam = Image.new('L', composite.size)
    edges = []
    for mask in masks:
        edges.append(ImageChops.subtract(mask.filter(ImageFilter.MaxFilter(3)),
                                         mask.filter(ImageFilter.MinFilter(3))))
    for index, edge in enumerate(edges):
        for other_index, other in enumerate(masks):
            if index != other_index:
                seam = ImageChops.lighter(seam, ImageChops.multiply(edge, other))
    if seam.getbbox() is None:
        return composite
    alpha = composite.getchannel('A')
    interior = alpha.point(lambda value: 255 if value == 255 else 0)
    interior = interior.filter(ImageFilter.MinFilter(3))
    seam = ImageChops.multiply(seam.filter(ImageFilter.MaxFilter(2 * math.ceil(seam_width) + 1)).filter(ImageFilter.GaussianBlur(0.5)), interior)
    blurred = composite.convert('RGBa').filter(ImageFilter.GaussianBlur(radius)).convert('RGBA')
    result = Image.composite(blurred, composite, seam)
    result.putalpha(alpha)
    return result


def compose_frames(sequences, shape, seam_blur=3.0, overlap=0.25, seam_width=4.0, check_cancel=None):
    """Return joined frames and fixed source offsets, preserving the source images.

    The first sequence is the fixed corner/pivot. Every other sequence is moved
    inward until its opaque pixels overlap the pivot in every animation frame.
    """
    if type(seam_width) not in (int, float) or not math.isfinite(seam_width) or not 0 < seam_width <= 32:
        raise ValueError('Seam width must be finite, positive, and at most 32.')
    if type(seam_blur) not in (int, float) or not 0 <= seam_blur <= 32 or not math.isfinite(seam_blur):
        raise ValueError('Seam blur must be a finite number from 0 to 32.')
    if type(overlap) not in (int, float) or not 0 < overlap <= 0.5 or not math.isfinite(overlap):
        raise ValueError('Overlap must be a finite fraction greater than 0 and at most 0.5.')
    expected = 2 if shape in ('horizontal', 'vertical') else 3
    if not isinstance(sequences, (list, tuple)) or len(sequences) != expected:
        raise ValueError(f'{shape} requires {expected} source asteroid sequences.')
    if any(not isinstance(sequence, (list, tuple)) or not sequence for sequence in sequences):
        raise ValueError('Every source asteroid must contain animation frames.')
    frame_count = len(sequences[0])
    first = sequences[0][0]
    if not isinstance(first, Image.Image):
        raise ValueError('Source frames must be Pillow images.')
    width, height = first.size
    canvas_size, cells, directions = _layout(shape, width, height)
    frames = []
    masks = []
    counts = []
    bounds = []
    for sequence in sequences:
        if len(sequence) != frame_count:
            raise ValueError('All source asteroids must have the same number of frames.')
        source_frames = []
        source_masks = []
        source_counts = []
        for frame in sequence:
            if not isinstance(frame, Image.Image) or frame.size != (width, height):
                raise ValueError('All source frames must have the same dimensions.')
            copied = frame.convert('RGBA')
            mask = copied.getchannel('A').point(lambda value: 255 if value >= 128 else 0)
            count = mask.histogram()[255]
            if not count:
                raise ValueError('Source frames must contain opaque asteroid pixels (alpha at least 128).')
            source_frames.append(copied)
            source_masks.append(mask)
            source_counts.append(count)
        frames.append(source_frames)
        masks.append(source_masks)
        counts.append(source_counts)
        boxes = [frame.getchannel('A').getbbox() for frame in source_frames]
        bounds.append((min(box[0] for box in boxes), min(box[1] for box in boxes),
                       max(box[2] for box in boxes), max(box[3] for box in boxes)))

    offsets = _find_offsets(masks, counts, bounds, cells, cells, directions, overlap, canvas_size, check_cancel)
    if offsets is None:
        # Underfilled frames need their visible bounds aligned near the joining cell edges.
        aligned = _aligned_offsets(bounds, cells, directions, width, height)
        offsets = _find_offsets(masks, counts, bounds, aligned, cells, directions, overlap, canvas_size, check_cancel)
    if offsets is None:
        raise ValueError(f'Cannot join source asteroids in {shape} across every frame '
                         'while keeping their grid cells occupied. Try different sources or less overlap.')

    results = []
    for frame in range(frame_count):
        composite = Image.new('RGBA', canvas_size)
        placed_masks = []
        for index, offset in enumerate(offsets):
            composite.alpha_composite(frames[index][frame], dest=tuple(offset))
            mask = Image.new('L', canvas_size)
            mask.paste(masks[index][frame], tuple(offset))
            placed_masks.append(mask)
        results.append(_soften_seams(composite, placed_masks, seam_blur, seam_width))
    return results, offsets
