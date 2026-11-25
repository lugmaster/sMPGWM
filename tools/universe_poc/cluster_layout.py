"""Deterministic envelope packing guided by the selected cluster function."""

import math

SYSTEM_GAP = 16
TOLERANCE = 1e-7


def place_systems(systems, points):
    count = len(systems)
    center_x = sum(x for x, _ in points) / count
    center_y = sum(y for _, y in points) / count
    centered = [(x - center_x, y - center_y) for x, y in points]
    mean_square = sum(x * x + y * y for x, y in centered) / count
    area = sum((system['radius'] + SYSTEM_GAP / 2) ** 2 for system in systems)
    scale = math.sqrt(area / mean_square) if mean_square > 0 else 1
    targets = [(x * scale, y * scale) for x, y in centered]
    order = sorted(range(count), key=lambda i: (math.hypot(*targets[i]), i))
    placed = []

    for index in order:
        system = systems[index]
        target_x, target_y = targets[index]
        radius = system['radius']
        if not placed:
            system.update(x=target_x, y=target_y)
            placed.append(system)
            continue

        candidates = []
        for other in placed:
            separation = radius + other['radius'] + SYSTEM_GAP
            for aim_x, aim_y in ((target_x, target_y), (0, 0)):
                dx, dy = aim_x - other['x'], aim_y - other['y']
                length = math.hypot(dx, dy)
                if length == 0:
                    dx, dy, length = 1, 0, 1
                candidates.append((other['x'] + dx * separation / length,
                                   other['y'] + dy * separation / length))

        # Intersections are placements touching two existing system envelopes.
        for a, first in enumerate(placed):
            first_radius = radius + first['radius'] + SYSTEM_GAP
            for b in range(a):
                second = placed[b]
                second_radius = radius + second['radius'] + SYSTEM_GAP
                dx, dy = second['x'] - first['x'], second['y'] - first['y']
                distance = math.hypot(dx, dy)
                if distance > first_radius + second_radius or distance < abs(first_radius - second_radius):
                    continue
                along = (first_radius ** 2 - second_radius ** 2 + distance ** 2) / (2 * distance)
                height = math.sqrt(max(0, first_radius ** 2 - along ** 2))
                base_x = first['x'] + along * dx / distance
                base_y = first['y'] + along * dy / distance
                offset_x, offset_y = -dy * height / distance, dx * height / distance
                candidates.append((base_x + offset_x, base_y + offset_y))
                candidates.append((base_x - offset_x, base_y - offset_y))

        # This tangent lies beyond every occupied envelope and is always feasible.
        rightmost = max(placed, key=lambda other: other['x'] + other['radius'])
        candidates.append((rightmost['x'] + rightmost['radius'] + radius + SYSTEM_GAP, rightmost['y']))
        candidates.sort(key=lambda p: (p[0] - target_x) ** 2 + (p[1] - target_y) ** 2)
        for x, y in candidates:
            if all(math.hypot(x - other['x'], y - other['y']) >=
                   radius + other['radius'] + SYSTEM_GAP - TOLERANCE for other in placed):
                system.update(x=x, y=y)
                placed.append(system)
                break
        else:
            raise ValueError('Unable to place a solar system without overlap')
