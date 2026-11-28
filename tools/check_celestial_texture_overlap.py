"""Sample exported runtime alpha textures with bilinear filtering in world space.

TEMPORARY-TEST: CELESTIAL-ALPHA-EXPLORATION-001
Remove this script once universe size and parallax settings are stable.

Export via CELESTIAL_OVERLAP_TEXTURES when running CelestialProcessTests, then pass
the factor subdirectory containing bodies.csv. Requires Pillow. This measures
texture-alpha intersection, not an exact framebuffer result for every camera.
"""

import argparse
import csv
import math
from pathlib import Path

from PIL import Image, ImageChops


def load_bodies(directory):
    bodies = []
    with (directory / "bodies.csv").open(newline="") as source:
        for row in csv.DictReader(source):
            body = {key: float(value) for key, value in row.items()}
            body["id"] = int(row["id"])
            with Image.open(directory / f"body-{body['id']}.png") as image:
                alpha = image.getchannel("A")
            assert alpha.size == (int(body["resolution"]),) * 2
            body["alpha"] = alpha
            body["bounds"] = alpha.getbbox()
            assert body["bounds"] is not None
            body["scale"] = 2 * body["radius"] / body["resolution"]
            bodies.append(body)
    assert len(bodies) > 1
    return bodies


def bounds(body, factor):
    left, top, right, bottom = body["bounds"]
    scale = body["scale"]
    x = factor * body["x"] - body["radius"]
    y = factor * body["y"] - body["radius"]
    # Include interpolation support outside the nonzero source texels.
    return (x + (left - 1) * scale, y + (top - 1) * scale,
            x + (right + 1) * scale, y + (bottom + 1) * scale)


def sample(body, factor, left, top, size, step, cutoff):
    scale = body["scale"]
    x = (left - factor * body["x"] + body["radius"]) / scale
    y = (top - factor * body["y"] + body["radius"]) / scale
    alpha = body["alpha"].transform(
        size, Image.Transform.AFFINE, (step / scale, 0, x, 0, step / scale, y),
        resample=Image.Resampling.BILINEAR)
    return alpha.point([255 if value / 255 > cutoff else 0 for value in range(256)])


def sweep(bodies, percentages, step, cutoff):
    for percent in percentages:
        factor = percent / 100
        rectangles = [bounds(body, factor) for body in bodies]
        overlaps = []
        for i, first in enumerate(bodies):
            for j in range(i):
                a, b = rectangles[i], rectangles[j]
                left, top = max(a[0], b[0]), max(a[1], b[1])
                right, bottom = min(a[2], b[2]), min(a[3], b[3])
                if left >= right or top >= bottom:
                    continue
                size = (math.ceil((right - left) / step), math.ceil((bottom - top) / step))
                first_mask = sample(first, factor, left, top, size, step, cutoff)
                second_mask = sample(bodies[j], factor, left, top, size, step, cutoff)
                if ImageChops.multiply(first_mask, second_mask).getbbox() is not None:
                    overlaps.append(f"{first['id']}:{bodies[j]['id']}")
        yield percent, len(overlaps), " ".join(overlaps)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("--percentages", type=float, nargs="+", default=[39, 40, 40.1, 40.2, 40.3, 40.4, 40.5, 41, 45, 60])
    parser.add_argument("--step", type=float, default=0.5, help="World units per sample")
    parser.add_argument("--alpha-cutoff", type=float, default=0.01)
    args = parser.parse_args()
    if args.step <= 0 or not 0 <= args.alpha_cutoff < 1 or any(not 1 <= p <= 100 for p in args.percentages):
        parser.error("Require step > 0, cutoff in [0,1), percentages in [1,100].")
    output = args.directory / "alpha-overlap.csv"
    with output.open("w", newline="") as target:
        writer = csv.writer(target)
        writer.writerow(["percent", "overlapping_pairs", "body_pairs"])
        for row in sweep(load_bodies(args.directory), args.percentages, args.step, args.alpha_cutoff):
            writer.writerow(row)
            print(f"{row[0]:g}%: {row[1]} alpha-overlapping pairs ({row[2]})", flush=True)
    print(f"Alpha > {args.alpha_cutoff}; sampling step {args.step} world units; report: {output}")


if __name__ == "__main__":
    main()
