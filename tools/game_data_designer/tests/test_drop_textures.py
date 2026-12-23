import shutil

from tools.game_data_designer.catalog import CATEGORY_DOCUMENT
from tools.game_data_designer.errors import DesignerError
from tools.game_data_designer.store import Store
from tools.game_data_designer.tests.database import SEED, StoreTest
from tools.game_data_designer.yaml_io import at_pointer, parse_yaml


class DropTextureTests(StoreTest):
    def category(self, key):
        return next(row for row in self.store.list_records(CATEGORY_DOCUMENT) if row['key'] == key)

    def upload(self, filename, art='soil'):
        raw = self.store.drop_texture(f'res://assets/world/item_drops/{art}_drop.png')
        return self.store.upload_drop_texture('scrapyard', filename, raw)

    def commit(self, *records):
        identity = self.store.status()
        drafts = [dict(id=record['id'], value=record['value']) for record in records]
        result = self.store.commit_drafts(identity['database_id'], identity['revision'], drafts)
        return self.exports / result['export']['directory']

    def test_material_only_override_default_and_reset_export_only_referenced_pngs(self):
        default = next(row for row in self.store.snapshot()['records'] if row['id'] == 'document:' + CATEGORY_DOCUMENT)
        self.assertEqual(['DefaultDropTexturePath'], default['pointer'])
        self.assertEqual('res://assets/world/item_drops/crate_drop.png', default['value'])
        previous = self.store.get_document(CATEGORY_DOCUMENT)
        material = self.category('material')
        material['value']['DropTexturePath'] = self.upload('materials.png')
        self.upload('unused.png')
        bundle = self.commit(material)
        self.assertEqual([bundle / 'item_drops/scrapyard/materials.png'], list(bundle.rglob('*.png')))
        for entry in self.store.list_documents():
            self.assertEqual(entry['path'] == CATEGORY_DOCUMENT, entry['modified'], entry['path'])
        exported = parse_yaml((bundle / 'config' / CATEGORY_DOCUMENT).read_bytes())
        self.assertEqual(material['value'], at_pointer(exported, material['pointer']))
        at_pointer(exported, material['pointer']).pop('DropTexturePath')
        self.assertEqual(dict(previous, Version='6.1'), exported)
        material['value'].pop('DropTexturePath')
        bundle = self.commit(material)
        self.assertEqual([], list(bundle.rglob('*.png')))
        self.assertEqual(previous, self.store.get_document(CATEGORY_DOCUMENT))
        default['value'] = self.upload('replacement.png', 'crystal')
        bundle = self.commit(default, material)
        self.assertTrue((bundle / 'item_drops/scrapyard/replacement.png').exists())
        self.assertEqual(default['value'], self.store.get_document(CATEGORY_DOCUMENT)['DefaultDropTexturePath'])

    def test_new_category_and_item_rename_bundle_and_fresh_restore(self):
        path = self.upload('scrap.png')
        salvage = self.store.create_record(CATEGORY_DOCUMENT, dict(
            Id='salvage', DisplayName='Salvage', Description='Scrap recovered from wrecks.',
            ItemKind='material', TabCategoryId='crafting', CanStack=True, DropTexturePath=path))
        scrap = self.store.create_record('items/materials.yml', dict(
            Id='wreck_scrap', CategoryId='salvage', DisplayName='Wreck scrap', Description='Scrap', Mass=1))
        salvage['value'].update(Id='wreckage', DropGroups=[dict(Members=[dict(ItemId='wreck_scrap')])])
        scrap['value']['Id'] = 'renamed_scrap'
        bundle = self.commit(salvage, scrap)
        saved = self.category('wreckage')['value']
        self.assertEqual('renamed_scrap', saved['DropGroups'][0]['Members'][0]['ItemId'])
        self.assertEqual(self.store.drop_texture(path), (bundle / 'item_drops/scrapyard/scrap.png').read_bytes())
        self.store.close()
        self.store = Store(self.root / 'other.sqlite3', SEED, self.exports)
        identity = self.store.status()
        self.store.restore(bundle.name, identity['database_id'], identity['revision'])
        self.assertEqual(saved, self.category('wreckage')['value'])
        self.assertEqual((bundle / 'item_drops/scrapyard/scrap.png').read_bytes(), self.store.drop_texture(path))
        other = self.exports / self.store.export()['directory']
        self.assertTrue((other / 'item_drops/scrapyard/scrap.png').is_file())
        self.assertEqual('wreckage', parse_yaml((other / 'config/items/materials.yml').read_bytes())['Items'][-1]['CategoryId'])

    def test_group_upload_rename_and_bundle_integrity(self):
        resource = self.category('resource')
        group = resource['value']['DropGroups'][0]
        group['DropTexturePath'] = self.upload('metals.png')
        for row in group['Members']:
            del row['Tint']
        resource['value']['Id'] = 'minerals'
        bundle = self.commit(resource)
        self.assertEqual(group, self.category('minerals')['value']['DropGroups'][0])
        self.assertEqual(6, len(group['Members']))
        snapshot = self.store.snapshot()
        rule = next(rule for rule in snapshot['reference_rules']
                    if rule['document'] == 'enemies.yml' and rule['path'] == ['**', 'ItemId'])
        self.assertEqual({'field': 'CategoryId', 'in': ['minerals']}, rule['target_where'])
        png = bundle / 'item_drops/scrapyard/metals.png'
        png.write_bytes(b'corrupted')
        with self.assertRaisesRegex(DesignerError, 'recorded hashes'):
            self.store.restore(bundle.name, snapshot['database_id'], snapshot['revision'])
        unverified = self.exports / 'game_data_v6.7'
        shutil.copytree(bundle, unverified)
        with self.assertRaisesRegex(DesignerError, 'Invalid pickup PNG'):
            self.store.restore(unverified.name, snapshot['database_id'], snapshot['revision'])
        (unverified / 'item_drops/scrapyard/metals.png').unlink()
        with self.assertRaisesRegex(DesignerError, 'exactly the referenced'):
            self.store.restore(unverified.name, snapshot['database_id'], snapshot['revision'])
        self.assertEqual(snapshot['revision'], self.store.status()['revision'])

    def test_invalid_category_kind_tints_group_members_and_texture_paths(self):
        record = self.category('resource')
        for path in ('user://item_drops/pack/no-such.png', 'res://assets/world/item_drops/no-such.png'):
            with self.subTest(path=path), self.assertRaisesRegex(DesignerError, 'resource.*Missing pickup PNG'):
                self.store.update_record(record['id'], dict(record['value'], DropTexturePath=path))
        for member, message in ((dict(ItemId='iron_ore'), 'duplicate DropGroups'),
                                (dict(ItemId='hydrogen'), 'another category'),
                                (dict(ItemId='unobtainium'), 'unknown items'),
                                (dict(ItemId='iron_ore', Tint=[-0.1, 0, 0]), 'Tint'),
                                (dict(ItemId='iron_ore', Tint=[0, 0, 1.1]), 'Tint'),
                                (dict(ItemId='iron_ore', Tint=[True, 1, 0]), 'Tint'),
                                (dict(ItemId='iron_ore', Tint=[1, 1]), 'Tint')):
            groups = record['value']['DropGroups'] + [dict(Members=[member])]
            with self.subTest(member=member), self.assertRaisesRegex(DesignerError, message):
                self.store.update_record(record['id'], dict(record['value'], DropGroups=groups))
        with self.assertRaisesRegex(DesignerError, 'incompatible ItemKind'):
            self.store.update_record(record['id'], dict(record['value'], ItemKind='material'))
        self.assertEqual(record, self.category('resource'))
        self.assertEqual(0, self.store.status()['revision'])
