import copy
import hashlib
import json
import os
import re
import shutil
import sqlite3
import threading
import uuid
from contextlib import contextmanager
from datetime import datetime, timezone
from pathlib import Path, PurePosixPath

from .catalog import (
    CATEGORY_DOCUMENT,
    bundle_path,
    celestial_types,
    describe_collections,
    describe_entities,
    describe_references,
    schema_for_path,
)
from .errors import DesignerError
from .drop_textures import DropTextures, MAX_BYTES
from .designer_metadata import reference_rules
from .validation import schema_errors, validate_documents
from .yaml_io import at_pointer, encode, parse_yaml, render_yaml, schema_valid, set_pointer


class Store:
    DATABASE_FORMAT = "21"
    EXPORT_MAJOR = 6
    EXPORT_DIRECTORY = re.compile(rf"game_data_v{EXPORT_MAJOR}\.([0-9]+)")
    COLLECTION_DOCUMENTS = frozenset(collection.document for collection in describe_collections())

    def __init__(self, database_path, seed_path, export_path):
        self.database_path = Path(database_path)
        self.export_path = Path(export_path).resolve()
        self.database_path.parent.mkdir(parents=True, exist_ok=True)
        self.export_path.mkdir(parents=True, exist_ok=True)
        self._lock = threading.RLock()
        self._db = sqlite3.connect(self.database_path, isolation_level=None, check_same_thread=False)
        self._db.row_factory = sqlite3.Row
        bundled = Path(os.environ.get("DESIGNER_DROP_TEXTURES", Path(seed_path).parent / "world/item_drops"))
        self._textures = DropTextures(self._db, bundled.resolve())
        self._db.execute("PRAGMA foreign_keys = ON")
        self._db.execute("PRAGMA journal_mode = WAL")
        self._db.execute("PRAGMA busy_timeout = 10000")
        self._db.create_function("schema_valid", 2, schema_valid, deterministic=True)
        try:
            self._db.executescript(Path(__file__).with_name("database.sql").read_text(encoding="utf-8"))
            with self._transaction():
                initialized = self._db.execute("SELECT value FROM metadata WHERE key = 'initialized'").fetchone()
                if initialized is None:
                    self._seed(Path(seed_path))
                elif initialized[0] != self.DATABASE_FORMAT:
                    raise DesignerError("Unsupported authoring database format", 409)
                self._db.execute("INSERT OR IGNORE INTO metadata VALUES ('database_id', ?)", (uuid.uuid4().hex,))
                self._db.execute("INSERT OR IGNORE INTO metadata VALUES ('revision', '0')")
            self._recover_exports()
        except BaseException:
            self._db.close()
            raise

    def close(self):
        with self._lock:
            self._db.close()

    @contextmanager
    def _transaction(self):
        self._db.execute("BEGIN IMMEDIATE")
        try:
            yield
            self._db.commit()
        except BaseException:
            self._db.rollback()
            raise

    @staticmethod
    def _valid_path(path):
        parsed = PurePosixPath(path)
        if not path or "\\" in path or "\0" in path or parsed.is_absolute() or ".." in parsed.parts or str(parsed) != path:
            raise DesignerError("Expected a relative catalogue path with forward slashes")
        return path

    def _seed(self, seed_path):
        raw_files = {}
        documents = {}
        schemas = {}
        for path in sorted(seed_path.rglob("*")):
            if not path.is_file() or path.suffix not in (".yml", ".yaml"):
                continue
            relative = path.relative_to(seed_path)
            if len(relative.parts) < 2 or relative.parts[0] not in ("entities", "schemas"):
                raise DesignerError(f"{relative.as_posix()}: YAML must be under entities/ or schemas/", 422)
            name = self._valid_path(PurePosixPath(*relative.parts[1:]).as_posix())
            if name in raw_files:
                raise DesignerError(f"{name}: entity and schema paths must be distinct", 422)
            raw = path.read_bytes()
            try:
                value = parse_yaml(raw)
            except (ValueError, TypeError) as error:
                raise DesignerError(f"{name}: {error}") from error
            raw_files[name] = raw
            destination = schemas if relative.parts[0] == "schemas" else documents
            destination[name] = value
        if not documents:
            raise DesignerError(f"No YAML game data found in {seed_path}")
        self._validate(documents, schemas)
        for name, raw in raw_files.items():
            is_schema = name in schemas
            value = schemas[name] if is_schema else documents[name]
            schema = {"type": "object"} if is_schema else schemas[schema_for_path(name)]
            self._db.execute(
                "INSERT INTO files VALUES (?, ?, ?, ?, ?, ?)",
                (name, int(is_schema), raw, encode(value), encode(value), encode(schema)),
            )
        self._reindex(documents)
        # A fresh authoring volume can share its export directory with earlier databases.
        versions = [int(match[1]) for path in self.export_path.iterdir()
                    if (match := self.EXPORT_DIRECTORY.fullmatch(path.name)) and path.is_dir()]
        if versions:
            self._db.execute("INSERT INTO metadata VALUES ('version_floor', ?)", (encode((self.EXPORT_MAJOR, max(versions))),))
        self._db.execute("INSERT INTO metadata VALUES ('initialized', ?)", (self.DATABASE_FORMAT,))

    def _validate(self, documents, schemas):
        try:
            encode(documents)
            errors = validate_documents(documents, schemas)
        except (ValueError, TypeError, KeyError, IndexError) as error:
            raise DesignerError(f"Invalid catalogue: {error}", 422) from error
        if errors:
            raise DesignerError("\n".join(errors[:30]), 422)
        return self._textures.referenced_files(documents)

    def drop_texture(self, path):
        with self._lock:
            return self._textures.read(path)

    def upload_drop_texture(self, pack, filename, raw):
        with self._lock, self._transaction():
            return self._textures.stage(f"user://item_drops/{pack}/{filename}", raw, upload=True)

    def _documents(self, is_schema=False):
        return {
            row["path"]: json.loads(row["body_json"])
            for row in self._db.execute("SELECT path, body_json FROM files WHERE is_schema = ? ORDER BY path", (int(is_schema),))
        }

    def _file(self, path, editable=False):
        self._valid_path(path)
        row = self._db.execute("SELECT * FROM files WHERE path = ?", (path,)).fetchone()
        if row is None:
            raise DesignerError(f"Unknown document: {path}", 404)
        if editable and row["is_schema"]:
            raise DesignerError("Schema files are read-only", 409)
        return row

    def _entity(self, record_id):
        row = self._db.execute("SELECT * FROM entities WHERE id = ?", (record_id,)).fetchone()
        if row is None:
            raise DesignerError(f"Unknown record: {record_id}", 404)
        return row

    @staticmethod
    def _valid_key(value):
        return type(value) is int or (isinstance(value, str) and bool(value.strip()))

    @staticmethod
    def _record(row, documents):
        pointer = json.loads(row["pointer"])
        return {
            "id": row["id"], "kind": row["kind"], "key": row["key"],
            "document": row["document"], "pointer": pointer,
            "key_field": row["key_field"],
            "value": at_pointer(documents[row["document"]], pointer),
        }

    def _reindex(self, documents, renames=None):
        self._db.execute("DELETE FROM entity_references")
        if renames:
            for record_id in renames:
                self._db.execute("UPDATE entities SET key = ? WHERE id = ?", ('@rename-' + uuid.uuid4().hex, record_id))
            for record_id, key in renames.items():
                self._db.execute("UPDATE entities SET key = ? WHERE id = ?", (key, record_id))
        existing = {(row["kind"], row["key"]): row["id"] for row in self._db.execute("SELECT id, kind, key FROM entities")}
        self._db.execute("UPDATE entities SET pointer = json_array('@reindex', id)")
        current = {}
        for entity in describe_entities(documents):
            key = (entity.kind, entity.key)
            record_id = existing.get(key)
            fields = (entity.document, encode(entity.pointer), entity.key_field)
            if record_id is None:
                cursor = self._db.execute(
                    "INSERT INTO entities(kind, key, document, pointer, key_field) VALUES (?, ?, ?, ?, ?)",
                    (entity.kind, entity.key, *fields),
                )
                record_id = cursor.lastrowid
            else:
                self._db.execute("UPDATE entities SET document = ?, pointer = ?, key_field = ? WHERE id = ?", (*fields, record_id))
            current[key] = record_id
        for key, record_id in existing.items():
            if key not in current:
                self._db.execute("DELETE FROM entities WHERE id = ?", (record_id,))
        types = celestial_types(documents)
        for reference in describe_references(documents):
            if reference.target_kind == 'celestial_types':
                targets = (current['celestials', key] for key in types[reference.target_key])
            else:
                targets = (current[reference.target_kind, reference.target_key],)
            for target_id in targets:
                self._db.execute("INSERT INTO entity_references VALUES (?, ?, ?)",
                                 (reference.document, encode(reference.pointer), target_id))

    def _apply(self, documents, renames=None):
        self._validate(documents, self._documents(is_schema=True))
        for name, value in documents.items():
            self._db.execute("UPDATE files SET body_json = ? WHERE path = ? AND is_schema = 0", (encode(value), name))
        self._reindex(documents, renames)

    def _identity(self):
        values = dict(self._db.execute("SELECT key, value FROM metadata WHERE key IN ('database_id', 'revision')"))
        return {"database_id": values["database_id"], "revision": int(values["revision"])}

    def _bump_revision(self):
        self._db.execute("UPDATE metadata SET value = CAST(value AS INTEGER) + 1 WHERE key = 'revision'")

    def _assert_writable(self):
        if self._db.execute("SELECT 1 FROM exports WHERE state = 'pending'").fetchone():
            raise DesignerError("An export is pending; restart to recover an interrupted export", 409)

    def _check_revision(self, database_id, revision):
        if not isinstance(database_id, str) or type(revision) is not int:
            raise DesignerError("database_id and integer revision are required", 422)
        identity = self._identity()
        if identity["database_id"] != database_id or identity["revision"] != revision:
            raise DesignerError("Stale data found — hit Refresh!", 409)
        self._assert_writable()

    def status(self):
        with self._lock:
            latest = self._db.execute("SELECT major, minor FROM exports WHERE state = 'complete' ORDER BY id DESC LIMIT 1").fetchone()
            return {
                **self._identity(),
                "status": "ok",
                "documents": self._db.execute("SELECT count(*) FROM files WHERE is_schema = 0").fetchone()[0],
                "schemas": self._db.execute("SELECT count(*) FROM files WHERE is_schema = 1").fetchone()[0],
                "records": self._db.execute("SELECT count(*) FROM entities").fetchone()[0],
                "last_export": f"{latest[0]}.{latest[1]}" if latest else None,
            }

    def list_documents(self):
        with self._lock:
            result = []
            for row in self._db.execute("SELECT path, is_schema, body_json, original_json FROM files ORDER BY path"):
                result.append({
                    "path": row["path"], "is_schema": bool(row["is_schema"]),
                    "modified": row["body_json"] != row["original_json"],
                    "schema": schema_for_path(row["path"]) if not row["is_schema"] else None,
                })
            return result

    def get_document(self, path):
        with self._lock:
            return json.loads(self._file(path)["body_json"])

    def put_document(self, path, value):
        with self._lock, self._transaction():
            self._assert_writable()
            self._file(path, editable=True)
            documents = self._documents()
            documents[path] = value
            self._apply(documents)
            self._bump_revision()
            return value

    def list_records(self, document=None):
        with self._lock:
            if document is not None:
                self._file(document)
            documents = self._documents()
            rows = self._db.execute("SELECT * FROM entities ORDER BY id")
            return [self._record(row, documents) for row in rows if document is None or row["document"] == document]

    def create_record(self, document, value, collection=None):
        with self._lock, self._transaction():
            self._assert_writable()
            self._file(document, editable=True)
            if document == CATEGORY_DOCUMENT:
                raise DesignerError("Item categories are fixed and cannot be created", 409)
            documents = self._documents()
            choices = [item for item in describe_collections(documents) if item.document == document]
            if collection is not None:
                choices = [item for item in choices if "/".join(str(part) for part in item.pointer) == collection]
            if len(choices) != 1:
                raise DesignerError("Specify a collection from this document: " + ", ".join("/".join(str(part) for part in item.pointer) for item in choices))
            selected = choices[0]
            values = at_pointer(documents[document], selected.pointer)
            if not isinstance(values, list):
                raise DesignerError("This document is edited through PUT /document")
            values.append(copy.deepcopy(value))
            self._apply(documents)
            self._bump_revision()
            row = self._db.execute("SELECT * FROM entities WHERE document = ? AND pointer = ?", (document, encode((*selected.pointer, len(values) - 1)))).fetchone()
            return self._record(row, documents)

    def update_record(self, record_id, value):
        with self._lock, self._transaction():
            self._assert_writable()
            row = self._entity(record_id)
            new_key = value.get(row["key_field"]) if isinstance(value, dict) else None
            if self._valid_key(new_key) and new_key != row["key"]:
                duplicate = self._db.execute("SELECT id FROM entities WHERE kind = ? AND key = ?", (row["kind"], new_key)).fetchone()
                if duplicate:
                    raise DesignerError(f"Duplicate {row['kind']} identifier: {new_key}", 409)
            documents, renames = self._draft_documents([{"id": record_id, "value": value}])
            self._apply(documents, renames)
            self._bump_revision()
            return self._record(self._entity(record_id), documents)

    def delete_record(self, record_id):
        with self._lock, self._transaction():
            self._assert_writable()
            row = self._entity(record_id)
            if row["document"] == CATEGORY_DOCUMENT:
                raise DesignerError("Item categories are fixed and cannot be deleted", 409)
            pointer = json.loads(row["pointer"])
            if not pointer or not isinstance(pointer[-1], int):
                raise DesignerError("This record is part of the document structure and cannot be deleted", 409)
            usages = self._db.execute("""
                SELECT document, pointer FROM entity_references AS r WHERE target_id = ?
                AND NOT EXISTS (SELECT 1 FROM entity_references AS other
                    WHERE other.document = r.document AND other.pointer = r.pointer AND other.target_id != r.target_id)
            """, (record_id,))
            external_usages = [usage for usage in usages if usage["document"] != row["document"] or json.loads(usage["pointer"])[:len(pointer)] != pointer]
            if external_usages:
                raise DesignerError(f"Record is still referenced by {external_usages[0]['document']}; remove or replace its references first", 409)
            documents = self._documents()
            del at_pointer(documents[row["document"]], pointer[:-1])[pointer[-1]]
            self._apply(documents)
            self._bump_revision()

    def list_exports(self):
        with self._lock:
            return [self._export_result(row) for row in self._db.execute("SELECT * FROM exports WHERE state = 'complete' ORDER BY id")]

    @staticmethod
    def _settings_pointer(document):
        if document == CATEGORY_DOCUMENT:
            return ['DefaultDropTexturePath']
        if document == 'sound_effects.yml':
            return ['ShipSounds']
        if document == 'worlds/asteroids/asteroid_fields.yml':
            return ['Generation']
        return None if document in Store.COLLECTION_DOCUMENTS else []

    def snapshot(self):
        with self._lock, self._transaction():
            documents = self._documents()
            records = [self._record(row, documents) for row in self._db.execute("SELECT * FROM entities ORDER BY id")]
            by_document = {}
            for record in records:
                by_document.setdefault(record["document"], []).append(record)
            for path, value in documents.items():
                pointer = self._settings_pointer(path)
                if pointer is not None:
                    record = {"id": "document:" + path, "kind": "settings", "key": pointer[-1] if pointer else path,
                              "document": path, "pointer": pointer, "key_field": None, "value": at_pointer(value, pointer)}
                    records.append(record)
                    by_document.setdefault(path, []).append(record)
            references = []
            for row in self._db.execute("SELECT * FROM entity_references ORDER BY document, pointer"):
                pointer = json.loads(row["pointer"])
                owners = [record for record in by_document[row["document"]] if pointer[:len(record["pointer"])] == record["pointer"]]
                if not owners:
                    continue
                owner = max(owners, key=lambda record: len(record["pointer"]))
                relative = pointer[len(owner["pointer"]):]
                link = {"source_id": owner["id"], "target_id": row["target_id"],
                        "pointer": relative, "label": "/".join(str(part) for part in relative)}
                if pointer[0] == "RequiredPlanets" or pointer[-1] == "GameType":
                    link["target_field"] = "GameType"
                references.append(link)
            metadata = []
            collections = describe_collections(documents)
            for row in self._db.execute("SELECT path, schema_json FROM files WHERE is_schema = 0 ORDER BY path"):
                metadata.append({"path": row["path"], "schema": json.loads(row["schema_json"]),
                                 "value": documents[row["path"]],
                                 "collections": [{"pointer": list(collection.pointer), "kind": collection.kind,
                                                  "key_field": collection.key_field}
                                                 for collection in collections if collection.document == row["path"]]})
            return {**self._identity(), "status": self.status(), "documents": metadata, "records": records,
                    "references": references, "reference_rules": reference_rules(documents),
                    "drop_textures": self._textures.paths()}

    def validate_document(self, document, value):
        with self._lock:
            self._file(document, editable=True)
            try:
                encode(value)
                documents = self._documents()
                documents[document] = value
                errors = validate_documents(documents, self._documents(is_schema=True))
                if not errors:
                    self._textures.referenced_files(documents)
            except (TypeError, ValueError, DesignerError) as error:
                errors = [str(error)]
            return {"valid": not errors, "errors": errors[:30]}

    def _draft_documents(self, drafts):
        if not isinstance(drafts, list) or not drafts:
            raise DesignerError("At least one draft is required", 422)
        documents = self._documents()
        selections = []
        selected_ids = set()
        renames = {}
        reference_renames = {}
        for draft in drafts:
            if not isinstance(draft, dict) or set(draft) != {"id", "value"}:
                raise DesignerError("Each draft requires id and value", 422)
            record_id = draft["id"]
            expected_type = str if record_id == "document:" + CATEGORY_DOCUMENT else dict
            if not isinstance(draft["value"], expected_type):
                raise DesignerError("Invalid draft value type", 422)
            if type(record_id) not in (str, int) or record_id in selected_ids:
                raise DesignerError("Draft IDs must be unique record IDs", 422)
            selected_ids.add(record_id)
            if isinstance(record_id, str) and record_id.startswith("document:"):
                document = record_id[len("document:"):]
                self._file(document, editable=True)
                pointer = self._settings_pointer(document)
                if pointer is None:
                    raise DesignerError("Use the record IDs for this document", 422)
            else:
                if type(record_id) is not int:
                    raise DesignerError("Invalid draft record ID", 422)
                row = self._entity(record_id)
                document = row["document"]
                pointer = json.loads(row["pointer"])
                key = draft["value"].get(row["key_field"])
                if not self._valid_key(key):
                    raise DesignerError(f"Record requires a valid {row['key_field']}", 422)
                if key != row["key"]:
                    if document == CATEGORY_DOCUMENT:
                        raise DesignerError("Item categories are fixed and cannot be renamed", 409)
                    renames[record_id] = key
                    reference_renames[(row["kind"], row["key"])] = key
            for selected_document, selected_pointer, _ in selections:
                if selected_document == document and (pointer[:len(selected_pointer)] == selected_pointer or selected_pointer[:len(pointer)] == pointer):
                    raise DesignerError("A document and its nested entries cannot be committed together; keep only one draft for the overlapping data", 422)
            selections.append((document, pointer, draft["value"]))
        original_celestials = documents.get('worlds/celestial_definitions.yml', {}).get('Celestials', []).copy()
        for document, pointer, value in selections:
            if pointer:
                set_pointer(documents[document], pointer, copy.deepcopy(value))
            else:
                documents[document] = copy.deepcopy(value)
        for document in {selection[0] for selection in selections}:
            errors = schema_errors(documents[document], json.loads(self._file(document)["schema_json"]), document)
            if errors:
                raise DesignerError("\n".join(errors[:30]), 422)
        # A GameType belongs to all definitions sharing it. Splitting a group leaves its references in place.
        if original_celestials:
            replacements = {}
            for old, new in zip(original_celestials, documents['worlds/celestial_definitions.yml']['Celestials']):
                replacements.setdefault(old['GameType'], set()).add(new['GameType'])
            for old, values in replacements.items():
                if len(values) == 1 and old not in values:
                    reference_renames['celestial_types', old] = next(iter(values))
        if reference_renames:
            for reference in describe_references(documents):
                replacement = reference_renames.get((reference.target_kind, reference.target_key))
                if replacement is not None:
                    set_pointer(documents[reference.document], reference.pointer, replacement)
                    if reference.document == 'worlds/celestial_resources.yml' and reference.target_kind == 'celestial_types':
                        record = self._db.execute("SELECT id FROM entities WHERE document = ? AND pointer = ?",
                                                  (reference.document, encode(reference.pointer[:-1]))).fetchone()
                        renames[record["id"]] = replacement
        return documents, renames

    def commit_drafts(self, database_id, revision, drafts):
        with self._lock:
            with self._transaction():
                self._check_revision(database_id, revision)
                documents, renames = self._draft_documents(drafts)
                files = self._validate(documents, self._documents(is_schema=True))
                export_id = self._reserve_export(documents, files)
                self._db.execute("INSERT INTO export_changes VALUES (?, ?, ?, ?)",
                                 (export_id, encode(documents), encode(renames), revision))
            try:
                result = self._publish_export(export_id, files)
            except OSError as error:
                raise DesignerError(f"Export failed; drafts were not cleared. {error}", 500) from error
            return {**self._identity(), "export": result}

    def restore_options(self):
        with self._lock:
            known = {row["directory"]: self._export_result(row) for row in self._db.execute("SELECT * FROM exports WHERE state = 'complete'")}
            options = []
            for directory in self.export_path.iterdir():
                match = self.EXPORT_DIRECTORY.fullmatch(directory.name)
                if not match or not directory.is_dir() or directory.is_symlink():
                    continue
                info = known.get(directory.name, {"directory": directory.name, "version": f"{self.EXPORT_MAJOR}.{int(match[1])}",
                                                  "file_count": sum(1 for path in directory.rglob('*') if path.is_file()), "created_at": None})
                options.append({**info, "verified_history": directory.name in known})
            return sorted(options, key=lambda item: tuple(int(part) for part in item["version"].split('.')), reverse=True)

    def restore(self, directory, database_id, revision):
        with self._lock, self._transaction():
            self._check_revision(database_id, revision)
            if not isinstance(directory, str) or self.EXPORT_DIRECTORY.fullmatch(directory) is None:
                raise DesignerError("Choose a version folder from the export directory", 422)
            source = self._output_path(directory)
            if not source.is_dir():
                raise DesignerError("Export directory not found", 404)
            expected = {bundle_path(row["path"]): row["path"] for row in self._db.execute("SELECT path FROM files WHERE is_schema = 0")}
            files = {}
            for path in source.rglob('*'):
                if path.is_symlink():
                    raise DesignerError("Export folders cannot contain symbolic links", 422)
                if path.is_file():
                    relative = path.relative_to(source).as_posix()
                    if relative not in expected and (not relative.startswith("item_drops/") or path.stat().st_size > MAX_BYTES):
                        raise DesignerError(f"Unexpected or oversized export file: {relative}", 422)
                    files[relative] = path.read_bytes()
            if not expected.keys() <= files.keys():
                raise DesignerError("The export must contain the complete current set of game-data files", 422)
            existing = self._db.execute("SELECT * FROM exports WHERE directory = ? AND state = 'complete'", (directory,)).fetchone()
            if existing is not None:
                manifest = {path: hashlib.sha256(raw).hexdigest() for path, raw in files.items()}
                if manifest != json.loads(existing["manifest"]):
                    raise DesignerError("Export files differ from their recorded hashes", 422)
            documents = {}
            try:
                for relative, path in expected.items():
                    documents[path] = parse_yaml(files[relative])
            except Exception as error:
                raise DesignerError(f"Invalid export YAML: {error}", 422) from error
            textures = files.keys() - expected.keys()
            for relative in textures:
                self._textures.stage('user://' + relative, files[relative])
            required = self._validate(documents, self._documents(is_schema=True))
            if textures != required.keys():
                raise DesignerError("The bundle must include exactly the referenced pickup PNGs", 422)
            for relative, path in expected.items():
                value = documents[path]
                self._db.execute("UPDATE files SET original_bytes = ?, original_json = ?, body_json = ? WHERE path = ?",
                                 (files[relative], encode(value), encode(value), path))
            self._reindex(documents)
            self._bump_revision()
            version = tuple(int(part) for part in directory.removeprefix('game_data_v').split('.'))
            floor = self._db.execute("SELECT value FROM metadata WHERE key = 'version_floor'").fetchone()
            if floor is None or version > tuple(json.loads(floor[0])):
                self._db.execute("INSERT INTO metadata VALUES ('version_floor', ?) ON CONFLICT(key) DO UPDATE SET value = excluded.value", (encode(version),))
            return {**self._identity(), "directory": directory, "file_count": len(files)}

    @staticmethod
    def _export_result(row):
        return {"version": f"{row['major']}.{row['minor']}", "directory": row["directory"],
                "file_count": len(json.loads(row["manifest"])), "created_at": row["created_at"]}

    def _output_path(self, name):
        if Path(name).name != name or name in (".", ".."):
            raise DesignerError("Invalid export directory", 409)
        path = self.export_path / name
        if path.resolve().parent != self.export_path or path.is_symlink():
            raise DesignerError("Export directory must remain inside the export root", 409)
        return path

    def _remove_staging(self, name):
        if not name.startswith(".export-"):
            raise DesignerError("Invalid staging directory", 409)
        path = self._output_path(name)
        if path.exists():
            shutil.rmtree(path)

    def _verify_export(self, row):
        directory = self._output_path(row["directory"])
        manifest = json.loads(row["manifest"])
        actual = {path.relative_to(directory).as_posix(): hashlib.sha256(path.read_bytes()).hexdigest()
                  for path in directory.rglob("*") if path.is_file()}
        if actual != manifest:
            raise DesignerError(f"Incomplete or modified export: {directory.name}; restore it before restarting", 409)

    def _recover_exports(self):
        with self._lock, self._transaction():
            for row in self._db.execute("SELECT * FROM exports WHERE state = 'pending'").fetchall():
                if self._output_path(row["directory"]).exists():
                    self._verify_export(row)
                    self._finish_export(row["id"])
                else:
                    self._db.execute("DELETE FROM exports WHERE id = ?", (row["id"],))
                self._remove_staging(row["staging"])

    def _finish_export(self, export_id):
        change = self._db.execute("SELECT * FROM export_changes WHERE export_id = ?", (export_id,)).fetchone()
        if change is not None:
            if self._identity()["revision"] != change["expected_revision"]:
                raise DesignerError("Pending export revision mismatch; authored data was not replaced", 409)
            renames = {int(key): value for key, value in json.loads(change["renames_json"]).items()}
            self._apply(json.loads(change["documents_json"]), renames=renames)
            self._bump_revision()
            self._db.execute("DELETE FROM export_changes WHERE export_id = ?", (export_id,))
        self._db.execute("UPDATE exports SET state = 'complete' WHERE id = ?", (export_id,))

    def _reserve_export(self, documents, files):
        self._assert_writable()
        previous = self._db.execute("SELECT major, minor FROM exports ORDER BY major DESC, minor DESC LIMIT 1").fetchone()
        previous = tuple(previous) if previous else None
        floor = self._db.execute("SELECT value FROM metadata WHERE key = 'version_floor'").fetchone()
        if floor is not None:
            floor = tuple(json.loads(floor[0]))
            previous = max(previous, floor) if previous else floor
        version = (self.EXPORT_MAJOR, 1 if previous is None else previous[1] + 1)
        name = f"game_data_v{version[0]}.{version[1]}"
        if self._output_path(name).exists():
            raise DesignerError(f"Export already exists: {name}", 409)
        for path, value in documents.items():
            files[bundle_path(path)] = render_yaml(dict(value, Version=f"{version[0]}.{version[1]}"))
        manifest = {path: hashlib.sha256(raw).hexdigest() for path, raw in files.items()}
        staging_name = ".export-" + uuid.uuid4().hex
        cursor = self._db.execute("INSERT INTO exports(major, minor, state, directory, staging, manifest, created_at) VALUES (?, ?, 'pending', ?, ?, ?, ?)",
                                  (*version, name, staging_name, encode(manifest), datetime.now(timezone.utc).isoformat()))
        return cursor.lastrowid

    def _publish_export(self, export_id, files):
        row = self._db.execute("SELECT * FROM exports WHERE id = ?", (export_id,)).fetchone()
        staging_name = row["staging"]
        staging = self._output_path(staging_name)
        final = self._output_path(row["directory"])
        published = False
        try:
            staging.mkdir()
            for path, raw in files.items():
                target = staging / self._valid_path(path)
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes(raw)
            staging.rename(final)
            published = True
            with self._transaction():
                self._finish_export(export_id)
        except BaseException:
            if not published and not final.exists():
                self._remove_staging(staging_name)
                with self._transaction():
                    self._db.execute("DELETE FROM exports WHERE id = ? AND state = 'pending'", (export_id,))
            raise
        return self._export_result(self._db.execute("SELECT * FROM exports WHERE id = ?", (export_id,)).fetchone())

    def export(self):
        with self._lock:
            with self._transaction():
                documents = self._documents()
                files = self._validate(documents, self._documents(is_schema=True))
                export_id = self._reserve_export(documents, files)
            return self._publish_export(export_id, files)
