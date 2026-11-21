import json
from pathlib import Path
import sys
import tempfile
import unittest

from PIL import Image, ImageDraw

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from compound_atlas import build_compound_atlas, extract_compound_frame


class CompoundAtlasTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.source = self.root / 'source'
        self.source.mkdir()
        self.write_source()

    def write_source(self, width=32, height=32, asteroid_count=3, legacy=False, same_names=False, animation_count=3):
        frames = []
        columns = 4
        total = asteroid_count * 2 * animation_count
        rows = (total + columns - 1) // columns
        image = Image.new('RGBA', (columns * width, rows * height))
        for material_index, material in enumerate(('plain', 'Ore1')):
            for asteroid in range(asteroid_count):
                for frame_index in range(animation_count):
                    slot = len(frames)
                    x, y = slot % columns * width, slot // columns * height
                    tile = Image.new('RGBA', (width, height))
                    draw = ImageDraw.Draw(tile)
                    inset = max(3, width // 8) + frame_index
                    draw.ellipse((inset, inset, width - inset - 1, height - inset - 1),
                                 fill=(70 + asteroid * 50, 50 + material_index * 120,
                                       30 + frame_index * 70, 255))
                    image.paste(tile, (x, y))
                    frame = dict(asteroid_index=asteroid, variant='Shared' if same_names else material,
                                 material_id=material, source_family=material, frame_index=frame_index,
                                 x=x, y=y, width=width, height=height,
                                 style_seed=12346, shape_seed=23456 + asteroid, spin_seed=34567)
                    if legacy:
                        frame.pop('material_id')
                        frame.pop('source_family')
                    frames.append(frame)
        self.metadata = dict(schema_version=1 if width == height else 2, image='atlas.png',
                             width=image.width, height=image.height, columns=columns, rows=rows,
                             frame_count=total, variant_count=asteroid_count * 2,
                             settings=dict(asteroid_count=asteroid_count, frame_count=animation_count,
                                           resolution=width if width == height else f'{width}x{height}'),
                             frames=frames)
        if width == height:
            self.metadata['frame_size'] = width
        else:
            self.metadata.update(frame_width=width, frame_height=height)
        image.save(self.source / 'atlas.png')
        self.write_metadata()

    def write_metadata(self):
        (self.source / 'atlas.json').write_text(json.dumps(self.metadata), encoding='utf-8')

    def test_generates_three_doubles_two_triples_from_individual_source_frames(self):
        original_json = (self.source / 'atlas.json').read_bytes()
        original_png = (self.source / 'atlas.png').read_bytes()
        output = self.root / 'output'
        result = build_compound_atlas(self.source, output, seed=42, columns=6, seam_blur=0)
        self.assertEqual(len(result['compounds']), 30)
        self.assertEqual(len(result['frames']), 30)
        self.assertEqual(json.loads((output / 'atlas.json').read_text()), result)
        compounds = {compound['id']: compound for compound in result['compounds']}
        for material, asteroid in ((m, a) for m in ('plain', 'Ore1') for a in range(3)):
            selected = [compound for compound in result['compounds'] if compound['material_id'] == material and compound['source_asteroid_index'] == asteroid]
            self.assertEqual(sum(c['kind'] == 'double' for c in selected), 3)
            self.assertEqual(sum(c['kind'] == 'triple' for c in selected), 2)
            self.assertEqual(len({c['shape'] for c in selected if c['kind'] == 'triple'}), 2)
            pairs = {frozenset((f['asteroid_index'], f['frame_index']) for f in c['source_frames'])
                     for c in selected if c['kind'] == 'double'}
            self.assertEqual(len(pairs), 3)
            pools = {frozenset((f['asteroid_index'], f['frame_index']) for f in c['source_frames'])
                     for c in selected if c['kind'] == 'triple'}
            self.assertEqual(len(pools), 1)
            pool = next(iter(pools))
            self.assertTrue(all(pair < pool for pair in pairs))
            for compound in selected:
                count = 2 if compound['kind'] == 'double' else 3
                self.assertEqual(len(compound['source_frames']), count)
                self.assertEqual(len({(f['asteroid_index'], f['frame_index'])
                                      for f in compound['source_frames']}), count)
                self.assertEqual(len(compound['source_offsets']), count)
                self.assertEqual(len(compound['occupied_cells']), count)
                self.assertEqual(compound['frame_count'], 1)
        with Image.open(self.source / 'atlas.png') as source:
            source_image = source.convert('RGBA')
        source_frames = {(f.get('material_id', f['variant']), f['asteroid_index'], f['frame_index']): f
                         for f in self.metadata['frames']}
        occupied_atlas_cells = set()
        with Image.open(output / 'atlas.png') as opened:
            atlas = opened.convert('RGBA')
        for frame in result['frames']:
            compound = compounds[frame['compound_id']]
            x, y, width, height = (frame[key] for key in ('x', 'y', 'width', 'height'))
            self.assertEqual(x % 32, 0)
            self.assertEqual(y % 32, 0)
            self.assertIn((width, height), ((64, 32), (32, 64), (64, 64)))
            packed_cells = {tuple(cell) for cell in frame['occupied_cells']}
            self.assertFalse(occupied_atlas_cells & packed_cells)
            occupied_atlas_cells.update(packed_cells)
            self.assertEqual(packed_cells, {(x // 32 + cx, y // 32 + cy)
                                           for cx, cy in frame['local_occupied_cells']})
            tile = extract_compound_frame(atlas, frame, 32, 32, restore_orientation=True)
            self.assertTrue(tile.getchannel('A').getbbox())
            expected = Image.new('RGBA', tile.size)
            for selected, offset in zip(compound['source_frames'], compound['source_offsets']):
                original = source_frames[(compound['material_id'], selected['asteroid_index'], selected['frame_index'])]
                sx, sy = original['x'], original['y']
                source_tile = source_image.crop((sx, sy, sx + 32, sy + 32))
                expected.alpha_composite(source_tile, tuple(offset))
            self.assertEqual(tile.tobytes(), expected.tobytes())
            if compound['kind'] == 'triple':
                occupied = {tuple(cell) for cell in compound['occupied_cells']}
                missing = {(0, 0), (1, 0), (0, 1), (1, 1)} - occupied
                self.assertEqual(len(missing), 1)
                cell_x, cell_y = missing.pop()
                self.assertIsNone(tile.getchannel('A').crop(
                    (cell_x * 32, cell_y * 32, (cell_x + 1) * 32, (cell_y + 1) * 32)).getbbox())
        self.assertEqual((self.source / 'atlas.json').read_bytes(), original_json)
        self.assertEqual((self.source / 'atlas.png').read_bytes(), original_png)

    def test_same_seed_repeats_selection_offsets_and_pixels(self):
        first = build_compound_atlas(self.source / 'atlas.json', self.root / 'first', seed=97)
        second = build_compound_atlas(self.source / 'atlas.png', self.root / 'second', seed=97)
        self.assertEqual(first['compounds'], second['compounds'])
        self.assertEqual(first['frames'], second['frames'])
        self.assertEqual((self.root / 'first/atlas.png').read_bytes(),
                         (self.root / 'second/atlas.png').read_bytes())

    def test_legacy_frames_and_duplicate_names_do_not_mix_material_ids(self):
        self.write_source(legacy=True)
        legacy = build_compound_atlas(self.source, self.root / 'legacy')
        self.assertEqual({c['material_id'] for c in legacy['compounds']}, {'plain', 'Ore1'})
        self.write_source(same_names=True)
        result = build_compound_atlas(self.source, self.root / 'same_names')
        self.assertEqual(len(result['compounds']), 30)
        self.assertEqual({c['material_id'] for c in result['compounds']}, {'plain', 'Ore1'})

    def test_rectangular_source_cells_preserve_both_dimensions(self):
        self.write_source(width=64, height=128)
        result = build_compound_atlas(self.source, self.root / 'rectangular', seed=8)
        self.assertEqual((result['gridcell_width'], result['gridcell_height']), (64, 128))
        for frame in result['frames']:
            self.assertIn((frame['width'], frame['height']), ((128, 128), (64, 256), (128, 256)))
            self.assertIn(frame['rotation_degrees'], (0, 180))

    def test_fewer_than_three_source_frames_is_rejected(self):
        self.write_source(asteroid_count=3, animation_count=2)
        with self.assertRaises(ValueError):
            build_compound_atlas(self.source, self.root / 'invalid')
        self.assertFalse((self.root / 'invalid').exists())

    def test_one_asteroid_with_three_source_frames_is_sufficient(self):
        self.write_source(asteroid_count=1, animation_count=3)
        result = build_compound_atlas(self.source, self.root / 'one_asteroid')
        self.assertEqual(len(result['frames']), 10)
        for compound in result['compounds']:
            if compound['kind'] == 'triple':
                self.assertEqual({(f['asteroid_index'], f['frame_index']) for f in compound['source_frames']},
                                 {(0, 0), (0, 1), (0, 2)})

    def test_rejects_empty_duplicate_and_out_of_bounds_frames(self):
        for mutation in ('empty', 'duplicate', 'out_of_bounds'):
            with self.subTest(mutation=mutation):
                self.write_source()
                if mutation == 'empty':
                    self.metadata['frames'] = []
                elif mutation == 'duplicate':
                    self.metadata['frames'].append(dict(self.metadata['frames'][0]))
                else:
                    self.metadata['frames'][0]['x'] = self.metadata['width']
                self.write_metadata()
                with self.assertRaises(ValueError):
                    build_compound_atlas(self.source, self.root / mutation)

    def test_cancellation_never_publishes_output(self):
        output = self.root / 'cancelled'
        with self.assertRaises(InterruptedError):
            build_compound_atlas(self.source, output, cancel=lambda: True)
        self.assertFalse(output.exists())

    def test_group_selection_is_independent_of_other_groups(self):
        from compound_atlas import _make_compounds
        group = {'variant': 'plain', 'source_family': 'plain', 'asteroids': {0: {i: () for i in range(8)}}}
        first = _make_compounds({'plain': group}, 42, 1)
        group['asteroids'][1] = {i: () for i in range(8)}
        second = _make_compounds({'plain': group}, 42, 1)
        self.assertEqual(first, second[:5])
        for compound in second:
            self.assertEqual({f['asteroid_index'] for f in compound['source_frames']},
                             {compound['source_asteroid_index']})

    def test_cannot_overwrite_source_atlas(self):
        original = (self.source / 'atlas.png').read_bytes()
        with self.assertRaises((ValueError, FileExistsError)):
            build_compound_atlas(self.source, self.source)
        self.assertEqual((self.source / 'atlas.png').read_bytes(), original)


if __name__ == '__main__':
    unittest.main()
