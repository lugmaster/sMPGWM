from copy import deepcopy
import json
from pathlib import Path
import sys
import tempfile
import unittest
from types import SimpleNamespace
from unittest.mock import Mock

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from material_renderer import material_for_preset
from material_presets import (
    FAMILY_NAMES, MAX_MATERIALS, MaterialPresetStore, material_source, ordered_materials,
    validate_materials, validate_snapshot,
)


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
        for mutation in ('extra_family_without_source', 'missing_setting'):
            payload = self.payload()
            if mutation == 'extra_family_without_source':
                payload['materials']['Ore9'] = payload['materials']['Ore1']
            else:
                del payload['materials']['Ore1']['brightness']
            with self.assertRaises(ValueError):
                self.store.save(payload)
        self.assertEqual(list(self.root.iterdir()), [])

    def test_subset_add_remove_and_empty_revision_preserve_history(self):
        payload = self.payload()
        selected = ('Ore2', 'Ore1', 'RedCrystal', 'GreenCrystal', 'BlueCrystal')
        payload['materials'] = {family: payload['materials'][family] for family in selected}
        first = self.store.save(payload)
        self.assertEqual(list(first['materials']), ['Ore1', 'Ore2', 'BlueCrystal', 'GreenCrystal', 'RedCrystal'])
        second_payload = {'id': first['id'], 'base_revision': 1, 'name': first['name'],
                          'materials': deepcopy(first['materials'])}
        del second_payload['materials']['Ore2']
        second_payload['materials']['Crystal1'] = dict(
            second_payload['materials']['BlueCrystal'], source_family='BlueCrystal', name='IceCrystal')
        second = self.store.save(second_payload)
        self.assertEqual(material_source('Crystal1', second['materials']['Crystal1']), 'BlueCrystal')
        self.assertNotIn('Ore2', second['materials'])
        third = self.store.save({'id': first['id'], 'base_revision': 2, 'name': first['name'], 'materials': {}})
        self.assertEqual(third['materials'], {})
        self.assertEqual(self.store.get(first['id'], 1), first)
        self.assertEqual(self.store.get(first['id'], 2), second)
        self.assertEqual(self.store.get(first['id']), third)

    def test_more_than_eight_entries_per_type_and_count_limit(self):
        defaults = self.payload()['materials']
        materials = {}
        for number in range(1, 11):
            materials[f'Ore{number}'] = dict(defaults['Ore1'], source_family='Ore1')
            materials[f'Crystal{number}'] = dict(defaults['BlueCrystal'], source_family='BlueCrystal')
        normalized = validate_materials(materials)
        expected = [f'Ore{number}' for number in range(1, 11)]
        expected += [f'Crystal{number}' for number in range(1, 11)]
        self.assertEqual(ordered_materials(normalized), expected)
        materials = {f'Ore{number}': dict(defaults['Ore1'], source_family='Ore1')
                     for number in range(1, MAX_MATERIALS + 1)}
        self.assertEqual(len(validate_materials(materials)), MAX_MATERIALS)
        materials[f'Ore{MAX_MATERIALS + 1}'] = dict(defaults['Ore1'], source_family='Ore1')
        with self.assertRaises(ValueError):
            validate_materials(materials)

    def test_entry_identity_source_and_names_are_validated(self):
        original = self.payload()['materials']['Ore1']
        for entry_id, source in (
            ('Ore9', None), ('Ore9', 'Missing'), ('Ore9', 'BlueCrystal'),
            ('Crystal1', 'Ore1'), ('Ore1', 'BlueCrystal'), ('Ore0', 'Ore1'),
            ('Ore01', 'Ore1'), ('../Ore9', 'Ore1'), (True, 'Ore1'),
            ('Ore' + '1' * 62, 'Ore1'), ('Ore9', []),
        ):
            material = dict(original, source_family=source)
            with self.subTest(entry_id=entry_id, source=source), self.assertRaises(ValueError):
                validate_materials({entry_id: material})
        for name in ('', '../Ore1', 'two words', 'x' * 65, 123):
            with self.subTest(name=name), self.assertRaises(ValueError):
                validate_materials({'Ore1': dict(original, name=name)})
        self.assertEqual(validate_materials({}), {})
        for value in (None, [], 'materials'):
            with self.subTest(value=value), self.assertRaises(ValueError):
                validate_materials(value)

    def test_original_entries_and_old_snapshots_keep_their_schema(self):
        original = self.store.get('default')
        self.assertEqual(validate_snapshot(original), original)
        self.assertNotIn('source_family', validate_materials(original['materials'])['Ore1'])
        modified = deepcopy(original)
        del modified['materials']['Ore1']
        with self.assertRaises(ValueError):
            validate_snapshot(modified)

    def test_roughness_override_is_optional_and_round_trips_without_changing_old_snapshots(self):
        payload = self.payload()
        self.assertNotIn('use_original_roughness', validate_materials(payload['materials'])['Ore1'])
        for value in (True, False):
            payload['materials']['Ore1']['use_original_roughness'] = value
            saved = self.store.save(dict(payload, name=f'Roughness {value}'))
            self.assertIs(self.store.get(saved['id'])['materials']['Ore1']['use_original_roughness'], value)
        for value in (None, 0, 1, 'false', []):
            payload['materials']['Ore1']['use_original_roughness'] = value
            with self.subTest(value=value), self.assertRaises(ValueError):
                validate_materials(payload['materials'])

    def test_recolor_preserves_source_roughness_unless_explicitly_overridden(self):
        settings = dict(self.payload()['materials']['BlueCrystal'], use_original=False, color='#ff2200')
        for option in (None, True, False):
            with self.subTest(use_original_roughness=option):
                base = SimpleNamespace(links=[], is_linked=False, default_value=(0.2, 0.3, 0.4, 1.0))
                roughness = SimpleNamespace(links=['source roughness texture'], default_value=0.83)
                shader = SimpleNamespace(type='BSDF_PRINCIPLED', inputs={'Base Color': base, 'Roughness': roughness})
                links = Mock()
                material = SimpleNamespace(name='copied', node_tree=SimpleNamespace(nodes=[shader], links=links))
                source = Mock(name='source', use_nodes=True)
                source.name = 'Crystal source'
                source.copy.return_value = material
                source.as_pointer.return_value = 123
                values = dict(settings)
                if option is not None:
                    values['use_original_roughness'] = option
                result = material_for_preset(source, 'BlueCrystal', values, {})
                self.assertIs(result, material)
                self.assertNotEqual(base.default_value, (0.2, 0.3, 0.4, 1.0))
                if option is False:
                    links.remove.assert_called_once_with('source roughness texture')
                    self.assertEqual(roughness.default_value, settings['roughness'])
                else:
                    links.remove.assert_not_called()
                    self.assertEqual(roughness.default_value, 0.83)
                    self.assertEqual(roughness.links, ['source roughness texture'])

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
