import re
import unittest
from io import BytesIO

from fastapi import FastAPI
from fastapi.testclient import TestClient
from PIL import Image

from tools.game_data_designer.app import create_app, mount_frontend
from tools.game_data_designer.catalog import bundle_path
from tools.game_data_designer.tests.database import DatabaseTest, SEED
from tools.game_data_designer.yaml_io import parse_yaml


class ApiTests(DatabaseTest):
    def setUp(self):
        super().setUp()
        app = create_app(self.database, SEED, self.exports)
        self.client = self.enterContext(TestClient(app))

    def test_asset_urls_follow_nested_content_and_preserve_cached_builds(self):
        root = self.root / "frontend"
        (root / "vendor").mkdir(parents=True)
        (root / "index.html").write_text('<script src="/static/app.js"></script>', encoding="utf-8")
        (root / "app.js").write_text("import './vendor/module.js';", encoding="utf-8")
        module = root / "vendor/module.js"
        module.write_bytes(b"export default 1")

        def build():
            app = FastAPI()
            mount_frontend(app, root)
            client = self.enterContext(TestClient(app))
            url = client.get("/").text.split('"')[1]
            return client, url.removesuffix("app.js")

        first, prefix = build()
        module.touch()
        self.assertEqual(build()[1], prefix)
        module.write_bytes(b"export default 2")
        second, updated = build()
        self.assertNotEqual(updated, prefix)
        self.assertEqual(first.get(prefix + "vendor/module.js").content, b"export default 1")
        self.assertEqual(second.get(updated + "vendor/module.js").content, b"export default 2")
        self.assertEqual(second.get(prefix + "app.js").status_code, 404)

    def test_html_is_fresh_and_styles_and_modules_share_an_immutable_url_prefix(self):
        page = self.client.get("/")
        self.assertEqual(page.headers["cache-control"], "no-store")
        urls = re.findall(r'(?:href|src)="(/static/[^"]+)"', page.text)
        self.assertTrue(urls)
        prefix = urls[0].rsplit("/", 1)[0]
        self.assertRegex(prefix, r"^/static/[0-9a-f]{64}$")
        self.assertIn(f"{prefix}/app.js", urls)
        self.assertIn(f"{prefix}/app.css", urls)
        for url in [*urls, f"{prefix}/forms.js", f"{prefix}/vendor/ajv7.js"]:
            self.assertTrue(url.startswith(prefix + "/"))
            response = self.client.get(url)
            self.assertEqual(response.status_code, 200)
            self.assertIn("immutable", response.headers["cache-control"])
            media_type = "text/javascript" if url.endswith(".js") else "text/css"
            self.assertTrue(response.headers["content-type"].startswith(media_type))
        self.assertEqual(self.client.get("/static/app.js").status_code, 404)

    def test_mass_class_settings_in_snapshot_follow_document_edits(self):
        url = "/document?path=mass_classes.yml"
        document = self.client.get(url).json()
        document["MassClasses"][0]["RotationFactor"] = 0.41
        response = self.client.put(url, json=document)
        self.assertEqual(response.status_code, 200, response.text)
        records = self.client.get("/designer/snapshot").json()["records"]
        record = next(row for row in records if row["id"] == "document:mass_classes.yml")
        self.assertEqual(record["value"], document)

    def test_browse_and_upload_pngs_without_overwriting_other_drafts(self):
        snapshot = self.client.get('/designer/snapshot').json()
        endpoint = '/designer/drop-texture'
        crate = 'res://assets/world/item_drops/crate_drop.png'
        self.assertIn(crate, snapshot['drop_textures'])
        png = self.client.get(endpoint, params={'path': crate})
        self.assertEqual('image/png', png.headers['content-type'])
        self.assertTrue(png.content.startswith(b'\x89PNG'))
        params = dict(pack='scrapyard', filename='Wreck scrap.PNG')
        first = self.client.post(endpoint, params=params, content=png.content)
        self.assertEqual(201, first.status_code, first.text)
        path = first.json()['path']
        self.assertEqual('user://item_drops/scrapyard/Wreck scrap.PNG', path)
        image = BytesIO()
        Image.new('RGB', (12, 8), 'red').save(image, 'PNG')
        second = self.client.post(endpoint, params=params, content=image.getvalue())
        self.assertEqual(201, second.status_code)
        new_path = second.json()['path']
        self.assertNotEqual(path, new_path)
        self.assertEqual(png.content, self.client.get(endpoint, params={'path': path}).content)
        self.assertEqual(image.getvalue(), self.client.get(endpoint, params={'path': new_path}).content)
        current = self.client.get('/designer/snapshot').json()
        self.assertEqual(snapshot['revision'], current['revision'])
        self.assertIn(path, current['drop_textures'])
        self.assertIn(new_path, current['drop_textures'])

    def test_png_endpoints_reject_bad_paths_truncation_wrong_format_and_oversize(self):
        endpoint = '/designer/drop-texture'
        crate = 'res://assets/world/item_drops/crate_drop.png'
        png = self.client.get(endpoint, params={'path': crate}).content
        for path in ('C:/temp/file.png', 'user://item_drops/../file.png', crate + '/other.png',
                     'res://assets/world/item_drops/../other.png', 'user://item_drops/pack/file.png:foo.png'):
            with self.subTest(path=path):
                self.assertEqual(422, self.client.get(endpoint, params={'path': path}).status_code)
        for pack, filename in (('../', 'file.png'), ('pack', 'sub/file.png'), ('pack', '..\\file.png'),
                               ('pack', 'file.jpg'), ('', 'file.png'), ('pack', '.png')):
            with self.subTest(pack=pack, filename=filename):
                response = self.client.post(endpoint, params=dict(pack=pack, filename=filename), content=png)
                self.assertEqual(422, response.status_code)
        wide = BytesIO()
        Image.new('RGB', (1025, 1)).save(wide, 'PNG')
        for invalid, status in ((b'not png', 422), (png[:-1], 422), (png[:len(png)//2], 422), (wide.getvalue(), 422),
                                (bytes(4 * 1024 * 1024 + 1), 413)):
            self.assertEqual(status, self.client.post(endpoint, params={'filename': 'bad.png'}, content=invalid).status_code)
        paths = self.client.get('/designer/snapshot').json()['drop_textures']
        self.assertFalse(any(path.startswith('user://') for path in paths))

    def test_explicit_export_matches_seed_after_a_create_edit_delete_cycle(self):
        self.assertEqual(self.client.get("/health").status_code, 200)
        response = self.client.get("/records", params={"document": "ship_definitions.yml"})
        self.assertEqual(response.status_code, 200)
        ships = response.json()
        ship = ships[0]["value"].copy()
        ship["Name"] = "api_test_ship"
        created = self.client.post("/records", json={"document": "ship_definitions.yml", "value": ship})
        self.assertEqual(created.status_code, 201, created.text)
        record_id = created.json()["id"]
        ship["Health"] = 200
        updated = self.client.put(f"/records/{record_id}", json=ship)
        self.assertEqual(updated.status_code, 200, updated.text)
        self.assertEqual(updated.json()["value"]["Health"], 200)
        self.assertEqual(self.client.delete(f"/records/{record_id}").status_code, 204)
        self.assertEqual(self.client.get("/exports").json(), [])
        self.assertEqual(list(self.exports.glob("game_data_v*")), [])

        first = self.client.post("/exports", json={})
        self.assertEqual(first.status_code, 201, first.text)
        self.assertEqual(first.json()["version"], "6.1")
        output = self.exports / "game_data_v6.1"
        source_files = sorted((SEED / 'entities').rglob("*.yml"))
        self.assertEqual(len(list(output.rglob("*.yml"))), len(source_files))
        for source in source_files:
            self.assertEqual(parse_yaml((output / bundle_path(source.relative_to(SEED / 'entities').as_posix())).read_bytes()),
                             {**parse_yaml(source.read_bytes()), 'Version': '6.1'}, source)

    def test_invalid_export_and_record_requests_leave_state_unchanged(self):
        self.assertEqual(self.client.post("/exports", json={"extra": True}).status_code, 422)
        self.assertEqual(self.client.post("/records", json={"document": "ship_definitions.yml", "value": []}).status_code, 422)
        self.assertEqual(self.client.get("/exports").json(), [])
        self.assertEqual(self.client.get("/document", params={"path": "missing.yml"}).status_code, 404)

        url = "/document?path=ship_definitions.yml"
        original = self.client.get(url).json()
        invalid = dict(original)
        invalid["Ships"] = [dict(original["Ships"][0], Health=-1)]
        response = self.client.put(url, json=invalid)
        self.assertIn(response.status_code, (400, 422), response.text)
        self.assertEqual(self.client.get(url).json(), original)


if __name__ == "__main__":
    unittest.main()
