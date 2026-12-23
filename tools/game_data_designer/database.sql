CREATE TABLE IF NOT EXISTS drop_textures (
    path TEXT PRIMARY KEY,
    folded_path TEXT NOT NULL UNIQUE,
    png BLOB NOT NULL
) STRICT;

CREATE TABLE IF NOT EXISTS files (
    path TEXT PRIMARY KEY,
    is_schema INTEGER NOT NULL CHECK (is_schema IN (0, 1)),
    original_bytes BLOB NOT NULL,
    original_json TEXT NOT NULL CHECK (json_valid(original_json)),
    body_json TEXT NOT NULL CHECK (json_valid(body_json)),
    schema_json TEXT NOT NULL CHECK (json_valid(schema_json)),
    CONSTRAINT yaml_schema CHECK (schema_valid(schema_json, body_json) = 1)
) STRICT;

CREATE TABLE IF NOT EXISTS entities (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    kind TEXT NOT NULL,
    key ANY NOT NULL CHECK ((typeof(key) = 'text' AND length(trim(key)) > 0) OR typeof(key) = 'integer'),
    document TEXT NOT NULL REFERENCES files(path),
    pointer TEXT NOT NULL CHECK (json_valid(pointer)),
    key_field TEXT NOT NULL,
    UNIQUE (kind, key),
    UNIQUE (document, pointer)
) STRICT;

CREATE TABLE IF NOT EXISTS entity_references (
    document TEXT NOT NULL REFERENCES files(path),
    pointer TEXT NOT NULL CHECK (json_valid(pointer)),
    target_id INTEGER NOT NULL REFERENCES entities(id) ON DELETE RESTRICT,
    PRIMARY KEY (document, pointer, target_id)
) STRICT;

CREATE INDEX IF NOT EXISTS references_target ON entity_references(target_id);

CREATE TABLE IF NOT EXISTS exports (
    id INTEGER PRIMARY KEY,
    major INTEGER NOT NULL CHECK (major = 6),
    minor INTEGER NOT NULL CHECK (minor >= 0),
    state TEXT NOT NULL CHECK (state IN ('pending', 'complete')),
    directory TEXT NOT NULL UNIQUE,
    staging TEXT NOT NULL UNIQUE,
    manifest TEXT NOT NULL CHECK (json_valid(manifest)),
    created_at TEXT NOT NULL,
    UNIQUE (major, minor)
) STRICT;

CREATE TABLE IF NOT EXISTS metadata (
    key TEXT PRIMARY KEY,
    value TEXT NOT NULL
) STRICT;

CREATE TABLE IF NOT EXISTS export_changes (
    export_id INTEGER PRIMARY KEY REFERENCES exports(id) ON DELETE CASCADE,
    documents_json TEXT NOT NULL CHECK (json_valid(documents_json)),
    renames_json TEXT NOT NULL CHECK (json_valid(renames_json)),
    expected_revision INTEGER NOT NULL
) STRICT;
