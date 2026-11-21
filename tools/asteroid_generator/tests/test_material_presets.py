from copy import deepcopy
import json
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from material_presets import FAMILY_NAMES, MaterialPresetStore, validate_materials, validate_snapshot


class MaterialPresetTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.root = Path(self.temporary.name)
        self.store = MaterialPresetStore(self.root)

    def tearDown(self):
        self.temporary.cleanup()

    def payload(self, name='My minerals'):
        return {'id': None, 'base_revision': 0, 'name': name,
                'materials': self.store.get('default')['materials']}

    def test_save_reload_and_revision_pins_are_independent(self):
        payload = self.payload()
        payload['materials']['Ore1'].update(use_original=False, color='#FF6600', roughness=0.4)
        first = self.store.save(payload)
        self.assertEqual(first['materials']['Ore1']['color'], '#ff6600')
        original_bytes = (self.root / first['id'] / 'revisions/000001.json').read_bytes()
        pinned = deepcopy(first)
        second_payload = {'id': first['id'], 'base_revision': 1, 'name': 'Revised minerals',
                          'materials': first['materials']}
        second_payload['materials']['Ore1']['color'] = '#00ffff'
        second = self.store.save(second_payload)
        reopened = MaterialPresetStore(self.root)
        self.assertEqual(reopened.get(first['id']), second)
        self.assertEqual(reopened.get(first['id'], 1), pinned)
        self.assertEqual(original_bytes, (self.root / first['id'] / 'revisions/000001.json').read_bytes())
        second['materials']['Ore1']['color'] = '#123456'
        self.assertEqual(reopened.get(first['id'])['materials']['Ore1']['color'], '#00ffff')

    def test_original_is_builtin_and_protected(self):
        original = self.store.get('default')
        self.assertEqual(original['revision'], 1)
        self.assertTrue(original['read_only'])
        self.assertEqual(set(original['materials']), set(FAMILY_NAMES))
        self.assertEqual(list(self.root.iterdir()), [])
        for preset_id in ('default', '../default'):
            payload = self.payload()
            payload['id'] = preset_id
            with self.assertRaises(ValueError):
                self.store.save(payload)
        with self.assertRaises(ValueError):
            self.store.save(self.payload('  ORIGINAL MATERIALS  '))
        original['materials']['Ore1']['color'] = '#ffffff'
        with self.assertRaises(ValueError):
            validate_snapshot(original)
        self.assertNotEqual(self.store.get('default')['materials']['Ore1']['color'], '#ffffff')
        with self.assertRaises(KeyError):
            self.store.get('default', 2)

    def test_material_validation_is_strict(self):
        changes = (
            ('use_original', 1), ('color', '#fff'), ('color', '#gg0011'), ('color', 'red'),
            ('color', None), ('brightness', float('nan')), ('brightness', float('inf')),
            ('brightness', True), ('brightness', 0), ('brightness', 2.1),
            ('brightness', 10**400),
            ('roughness', False), ('roughness', -0.1), ('roughness', 1.1), ('extra', 4),
        )
        for key, value in changes:
            with self.subTest(key=key, value=value):
                payload = self.payload()
                payload['materials']['Ore1'][key] = value
                with self.assertRaises(ValueError):
                    self.store.save(payload)
        for mutation in ('missing_family', 'extra_family', 'missing_setting'):
            payload = self.payload()
            if mutation == 'missing_family':
                del payload['materials']['Ore1']
            elif mutation == 'extra_family':
                payload['materials']['Ore9'] = payload['materials']['Ore1']
            else:
                del payload['materials']['Ore1']['brightness']
            with self.assertRaises(ValueError):
                self.store.save(payload)
        self.assertEqual(list(self.root.iterdir()), [])

    def test_conflict_and_duplicate_names_do_not_write(self):
        first = self.store.save(self.payload())
        duplicate = self.payload(' MY MINERALS ')
        with self.assertRaises(ValueError):
            self.store.save(duplicate)
        stale = {'id': first['id'], 'base_revision': 0, 'name': first['name'], 'materials': first['materials']}
        with self.assertRaises(RuntimeError):
            self.store.save(stale)
        self.assertEqual(self.store.get(first['id'])['revision'], 1)
        self.assertFalse((self.root / first['id'] / 'revisions/000002.json').exists())

    def test_ids_revisions_names_and_payload_fields(self):
        for preset_id in ('../escape', 'C:/escape', 'A' * 32, '', True):
            with self.subTest(preset_id=preset_id), self.assertRaises(ValueError):
                self.store.get(preset_id)
        for revision in (True, -1, 1.1, '1', 2**31):
            with self.subTest(revision=revision), self.assertRaises(ValueError):
                self.store.get('default', revision)
        with self.assertRaises(KeyError):
            self.store.get('a' * 32)
        missing = self.payload()
        missing.update(id='a' * 32, base_revision=1)
        with self.assertRaises(KeyError):
            self.store.save(missing)
        for name in ('', ' ' * 4, 'x' * 65, 'line\nbreak', True):
            with self.subTest(name=name), self.assertRaises(ValueError):
                self.store.save(self.payload(name))
        invalid = self.payload()
        invalid['extra'] = True
        with self.assertRaises(ValueError):
            self.store.save(invalid)
        invalid = self.payload()
        invalid['base_revision'] = 1
        with self.assertRaises(ValueError):
            self.store.save(invalid)

    def test_library_sorting_and_snapshot_validation(self):
        self.store.save(self.payload('Zinc'))
        self.store.save(self.payload('copper'))
        self.assertEqual([p['name'] for p in self.store.list_presets()], ['Original materials', 'copper', 'Zinc'])
        preset = self.store.list_presets()[1]
        self.assertEqual(validate_snapshot(preset), preset)
        for key, value in (('read_only', True), ('revision', False), ('id', '../x'), ('name', 'Original materials')):
            changed = deepcopy(preset)
            changed[key] = value
            with self.subTest(key=key), self.assertRaises(ValueError):
                validate_snapshot(changed)
        changed = deepcopy(preset)
        changed['unknown'] = 1
        with self.assertRaises(ValueError):
            validate_snapshot(changed)

    def test_stored_identity_must_match_requested_revision(self):
        preset = self.store.save(self.payload())
        path = self.root / preset['id'] / 'revisions/000001.json'
        preset['revision'] = 2
        path.write_text(json.dumps(preset), encoding='utf-8')
        with self.assertRaises(ValueError):
            self.store.get(preset['id'], 1)


if __name__ == '__main__':
    unittest.main()
