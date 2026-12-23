import shutil

from tools.game_data_designer.catalog import CATEGORY_DOCUMENT, DROP_DOCUMENT, bundle_path
from tools.game_data_designer.errors import DesignerError
from tools.game_data_designer.store import Store
from tools.game_data_designer.tests.database import SEED, StoreTest
from tools.game_data_designer.yaml_io import at_pointer, parse_yaml


class DropTextureTests(StoreTest):
    def record(self, document, key):
        return next(row for row in self.store.list_records(document) if row['key'] == key)

    def upload(self, filename):
        raw = self.store.drop_texture('res://assets/world/item_drops/ore_drop.png')
        return self.store.upload_drop_texture('minerals', filename, raw)

    def commit(self, *records):
        identity = self.store.status()
        drafts = [dict(id=record['id'], value=record['value']) for record in records]
        result = self.store.commit_drafts(identity['database_id'], identity['revision'], drafts)
        return self.exports / result['export']['directory']

    def test_editing_shared_texture_only_changes_the_presentation_catalogue(self):
        previous = self.store.get_document(DROP_DOCUMENT)
        titanium = self.record(DROP_DOCUMENT, 'titanium_ore')
        lithium = self.record(DROP_DOCUMENT, 'lithium_ore')
        path = self.upload('metals.png')
        for record in (titanium, lithium):
            record['value']['TexturePath'] = path
        del lithium['value']['Tint']
        self.upload('unused.png')
        bundle = self.commit(titanium, lithium)
        self.assertEqual([bundle / 'item_drops/minerals/metals.png'], list(bundle.rglob('*.png')))
        for entry in self.store.list_documents():
            self.assertEqual(entry['path'] == DROP_DOCUMENT, entry['modified'], entry['path'])
        exported = parse_yaml((bundle / 'config/gameplay/item_drop_presentations.yml').read_bytes())
        for record in (titanium, lithium):
            self.assertEqual(record['value'], at_pointer(exported, record['pointer']))
            record['value'] = at_pointer(previous, record['pointer'])
        bundle = self.commit(titanium, lithium)
        self.assertEqual([], list(bundle.rglob('*.png')))
        self.assertEqual(previous, self.store.get_document(DROP_DOCUMENT))

    def test_shared_presentation_rename_rewrites_categories_and_subcategories_and_restores(self):
        path = self.upload('metals.png')
        presentation = self.store.create_record(DROP_DOCUMENT, dict(Id='metal', TexturePath=path))
        material = self.record(CATEGORY_DOCUMENT, 'material')
        material['value']['DropPresentationId'] = 'metal'
        resource = self.record(CATEGORY_DOCUMENT, 'resource')
        subcategories = resource['value']['Subcategories']
        for row in subcategories[:2]:
            row['DropPresentationId'] = 'metal'
        presentation['value']['Id'] = 'new_metal'
        bundle = self.commit(material, resource, presentation)
        saved = parse_yaml((bundle / bundle_path(CATEGORY_DOCUMENT)).read_bytes())
        self.assertEqual('new_metal', at_pointer(saved, material['pointer'])['DropPresentationId'])
        rows = at_pointer(saved, resource['pointer'])['Subcategories']
        self.assertEqual([dict(row, DropPresentationId='new_metal') for row in subcategories[:2]], rows[:2])
        self.assertEqual(subcategories[2:], rows[2:])
        with self.assertRaisesRegex(DesignerError, 'still referenced'):
            self.store.delete_record(presentation['id'])
        png = bundle / 'item_drops/minerals/metals.png'
        self.assertEqual(self.store.drop_texture(path), png.read_bytes())
        self.store.close()
        self.store = Store(self.root / 'other.sqlite3', SEED, self.exports)
        identity = self.store.status()
        self.store.restore(bundle.name, identity['database_id'], identity['revision'])
        self.assertEqual(saved, self.store.get_document(CATEGORY_DOCUMENT))
        self.assertEqual(png.read_bytes(), self.store.drop_texture(path))
        other = self.exports / self.store.export()['directory']
        self.assertTrue((other / 'item_drops/minerals/metals.png').is_file())

    def test_upload_and_bundle_integrity(self):
        presentation = self.record(DROP_DOCUMENT, 'iron_ore')
        presentation['value']['TexturePath'] = self.upload('iron.png')
        bundle = self.commit(presentation)
        snapshot = self.store.snapshot()
        rule = next(rule for rule in snapshot['reference_rules']
                    if rule['document'] == CATEGORY_DOCUMENT and rule['path'] == ['**', 'DropPresentationId'])
        self.assertEqual('item_drop_presentations', rule['target_kind'])
        png = bundle / 'item_drops/minerals/iron.png'
        png.write_bytes(b'corrupted')
        with self.assertRaisesRegex(DesignerError, 'recorded hashes'):
            self.store.restore(bundle.name, snapshot['database_id'], snapshot['revision'])
        unverified = self.exports / 'game_data_v6.7'
        shutil.copytree(bundle, unverified)
        with self.assertRaisesRegex(DesignerError, 'Invalid pickup PNG'):
            self.store.restore(unverified.name, snapshot['database_id'], snapshot['revision'])
        (unverified / 'item_drops/minerals/iron.png').unlink()
        with self.assertRaisesRegex(DesignerError, 'exactly the referenced'):
            self.store.restore(unverified.name, snapshot['database_id'], snapshot['revision'])
        self.assertEqual(snapshot['revision'], self.store.status()['revision'])

    def test_invalid_tints_and_texture_paths(self):
        record = self.record(DROP_DOCUMENT, 'titanium_ore')
        for path in ('user://item_drops/pack/no-such.png', 'res://assets/world/item_drops/no-such.png'):
            with self.subTest(path=path), self.assertRaisesRegex(DesignerError, 'titanium_ore.*Missing pickup PNG'):
                self.store.update_record(record['id'], dict(record['value'], TexturePath=path))
        for tint in ([-0.1, 0, 0], [0, 0, 1.1], [True, 1, 0], [1, 1]):
            with self.subTest(tint=tint), self.assertRaisesRegex(DesignerError, 'Tint'):
                self.store.update_record(record['id'], dict(record['value'], Tint=tint))
        self.assertEqual(record, self.record(DROP_DOCUMENT, 'titanium_ore'))
        self.assertEqual(0, self.store.status()['revision'])

    def test_subcategories_require_a_known_presentation_and_category_scoped_id(self):
        resource = self.record(CATEGORY_DOCUMENT, 'resource')
        item = self.record('items/resources.yml', 'titanium_ore')
        subcategories = resource['value']['Subcategories']
        for row, message in ((dict(subcategories[0], DropPresentationId='crate'), 'duplicate subcategory'),
                             (dict(Id='other', DropPresentationId='unknown'), 'unknown item_drop_presentations')):
            with self.subTest(row=row), self.assertRaisesRegex(DesignerError, message):
                self.store.update_record(resource['id'], dict(resource['value'], Subcategories=subcategories + [row]))
        with self.assertRaisesRegex(DesignerError, 'SubcategoryId'):
            self.store.update_record(item['id'], dict(item['value'], SubcategoryId='red_stardust'))
        self.assertEqual(0, self.store.status()['revision'])
        subcategories.append(dict(Id='red_stardust', DropPresentationId='titanium_ore'))
        item['value']['SubcategoryId'] = 'red_stardust'
        self.commit(resource, item)
        self.assertEqual(item['value'], self.record('items/resources.yml', 'titanium_ore')['value'])
