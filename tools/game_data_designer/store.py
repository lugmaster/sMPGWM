import copy
import hashlib
import json
import shutil
import sqlite3
import threading
import uuid
from contextlib import contextmanager
from datetime import datetime, timezone
from pathlib import Path, PurePosixPath

from .catalog import (
    describe_collections,
    describe_entities,
    describe_references,
    schema_for_path,
)
from .errors import DesignerError
from .validation import basic_schema_for_path, schema_errors, validate_documents
from .yaml_io import at_pointer, encode, parse_yaml, render_yaml, schema_valid, set_pointer


class Store:
    def __init__(self, database_path, seed_path, export_path):
        self.database_path = Path(database_path)
        self.export_path = Path(export_path).resolve()
        self.database_path.parent.mkdir(parents=True, exist_ok=True)
        self.export_path.mkdir(parents=True, exist_ok=True)
        self._lock = threading.RLock()
        self._db = sqlite3.connect(self.database_path, isolation_level=None, check_same_thread=False)
        self._db.row_factory = sqlite3.Row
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
                elif initialized[0] != "1":
                    raise DesignerError("Unsupported authoring database format", 409)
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
            name = self._valid_path(path.relative_to(seed_path).as_posix())
            raw = path.read_bytes()
            try:
                value = parse_yaml(raw)
            except (ValueError, TypeError) as error:
                raise DesignerError(f"{name}: {error}") from error
            raw_files[name] = raw
            destination = schemas if name.endswith(("_schema.yml", ".schema.yml")) else documents
            destination[name] = value
        if not documents:
            raise DesignerError(f"No YAML game data found in {seed_path}")
        self._validate(documents, schemas)
        for name, raw in raw_files.items():
            is_schema = name in schemas
            value = schemas[name] if is_schema else documents[name]
            schema_path = schema_for_path(name) if not is_schema else None
            schema = schemas[schema_path] if schema_path else basic_schema_for_path(name)
            self._db.execute(
                "INSERT INTO files VALUES (?, ?, ?, ?, ?, ?)",
                (name, int(is_schema), raw, encode(value), encode(value), encode(schema or {"type": "object"})),
            )
        self._reindex(documents)
        self._db.execute("INSERT INTO metadata VALUES ('initialized', '1')")

    @staticmethod
    def _validate(documents, schemas):
        try:
            encode(documents)
            errors = validate_documents(documents, schemas)
        except (ValueError, TypeError, KeyError, IndexError) as error:
            raise DesignerError(f"Invalid catalogue: {error}", 422) from error
        if errors:
            raise DesignerError("\n".join(errors[:30]), 422)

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
    def _record(row, documents):
        pointer = json.loads(row["pointer"])
        return {
            "id": row["id"], "kind": row["kind"], "key": row["key"],
            "document": row["document"], "pointer": pointer,
            "value": at_pointer(documents[row["document"]], pointer),
        }

    def _reindex(self, documents, renamed_id=None, new_key=None):
        self._db.execute("DELETE FROM entity_references")
        if renamed_id is not None:
            self._db.execute("UPDATE entities SET key = ? WHERE id = ?", (new_key, renamed_id))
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
        for reference in describe_references(documents):
            target_id = current.get((reference.target_kind, reference.target_key))
            if target_id is None:
                raise DesignerError(f"{reference.document}: unknown {reference.target_kind} reference {reference.target_key}", 422)
            self._db.execute("INSERT INTO entity_references VALUES (?, ?, ?)",
                             (reference.document, encode(reference.pointer), target_id))

    def _apply(self, documents, renamed_id=None, new_key=None):
        self._validate(documents, self._documents(is_schema=True))
        for name, value in documents.items():
            self._db.execute("UPDATE files SET body_json = ? WHERE path = ? AND is_schema = 0", (encode(value), name))
        self._reindex(documents, renamed_id, new_key)

    def status(self):
        with self._lock:
            latest = self._db.execute("SELECT major, minor FROM exports WHERE state = 'complete' ORDER BY id DESC LIMIT 1").fetchone()
            return {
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
            self._file(path, editable=True)
            documents = self._documents()
            documents[path] = value
            self._apply(documents)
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
            self._file(document, editable=True)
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
            row = self._db.execute("SELECT * FROM entities WHERE document = ? AND pointer = ?", (document, encode((*selected.pointer, len(values) - 1)))).fetchone()
            return self._record(row, documents)

    def update_record(self, record_id, value):
        with self._lock, self._transaction():
            row = self._entity(record_id)
            documents = self._documents()
            pointer = json.loads(row["pointer"])
            if not isinstance(value, dict) or not isinstance(value.get(row["key_field"]), str) or not value[row["key_field"]].strip():
                raise DesignerError(f"Record requires a nonempty {row['key_field']}", 422)
            new_key = value[row["key_field"]]
            rename = new_key != row["key"]
            if rename:
                duplicate = self._db.execute("SELECT id FROM entities WHERE kind = ? AND key = ?", (row["kind"], new_key)).fetchone()
                if duplicate:
                    raise DesignerError(f"Duplicate {row['kind']} identifier: {new_key}", 409)
            if pointer:
                set_pointer(documents[row["document"]], pointer, copy.deepcopy(value))
            else:
                documents[row["document"]] = copy.deepcopy(value)
            errors = schema_errors(documents[row["document"]], json.loads(self._file(row["document"])["schema_json"]), row["document"])
            if errors:
                raise DesignerError("\n".join(errors[:30]), 422)
            if rename:
                for reference in describe_references(documents):
                    if reference.target_kind == row["kind"] and reference.target_key == row["key"]:
                        set_pointer(documents[reference.document], reference.pointer, new_key)
            self._apply(documents, record_id if rename else None, new_key)
            return self._record(self._entity(record_id), documents)

    def delete_record(self, record_id):
        with self._lock, self._transaction():
            row = self._entity(record_id)
            pointer = json.loads(row["pointer"])
            if not pointer or not isinstance(pointer[-1], int):
                raise DesignerError("This record is part of the document structure and cannot be deleted", 409)
            usages = list(self._db.execute("SELECT document, pointer FROM entity_references WHERE target_id = ?", (record_id,)))
            external_usages = [usage for usage in usages if usage["document"] != row["document"] or json.loads(usage["pointer"])[:len(pointer)] != pointer]
            if external_usages:
                raise DesignerError(f"Record is still referenced by {external_usages[0]['document']}; remove or replace its references first", 409)
            documents = self._documents()
            del at_pointer(documents[row["document"]], pointer[:-1])[pointer[-1]]
            self._apply(documents)

    def list_exports(self):
        with self._lock:
            return [self._export_result(row) for row in self._db.execute("SELECT * FROM exports WHERE state = 'complete' ORDER BY id")]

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
                    self._db.execute("UPDATE exports SET state = 'complete' WHERE id = ?", (row["id"],))
                else:
                    self._db.execute("DELETE FROM exports WHERE id = ?", (row["id"],))
                self._remove_staging(row["staging"])

    def export(self, major=False):
        if not isinstance(major, bool):
            raise DesignerError("major must be a boolean", 422)
        with self._lock:
            with self._transaction():
                if self._db.execute("SELECT 1 FROM exports WHERE state = 'pending'").fetchone():
                    raise DesignerError("An export is pending; restart to recover an interrupted export", 409)
                self._validate(self._documents(), self._documents(is_schema=True))
                previous = self._db.execute("SELECT major, minor FROM exports ORDER BY id DESC LIMIT 1").fetchone()
                version = (1, 0) if previous is None else (previous[0] + 1, 0) if major else (previous[0], previous[1] + 1)
                name = f"game_date_v{version[0]}.{version[1]}"
                final = self._output_path(name)
                if final.exists():
                    raise DesignerError(f"Export already exists: {name}", 409)
                files = {}
                for row in self._db.execute("SELECT * FROM files ORDER BY path"):
                    files[row["path"]] = bytes(row["original_bytes"]) if row["body_json"] == row["original_json"] else render_yaml(json.loads(row["body_json"]))
                manifest = {path: hashlib.sha256(raw).hexdigest() for path, raw in files.items()}
                staging_name = ".export-" + uuid.uuid4().hex
                cursor = self._db.execute("INSERT INTO exports(major, minor, state, directory, staging, manifest, created_at) VALUES (?, ?, 'pending', ?, ?, ?, ?)",
                                          (*version, name, staging_name, encode(manifest), datetime.now(timezone.utc).isoformat()))
                export_id = cursor.lastrowid
            staging = self._output_path(staging_name)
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
                    self._db.execute("UPDATE exports SET state = 'complete' WHERE id = ?", (export_id,))
            except BaseException:
                if not published and not final.exists():
                    self._remove_staging(staging_name)
                    with self._transaction():
                        self._db.execute("DELETE FROM exports WHERE id = ? AND state = 'pending'", (export_id,))
                raise
            return self._export_result(self._db.execute("SELECT * FROM exports WHERE id = ?", (export_id,)).fetchone())
