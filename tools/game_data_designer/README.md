# Game Data Designer

Containerized Python REST API with an embedded SQLite database for authoring the bundled game data. The game continues to load YAML. The container has no dependency on a running game or Godot editor.

## Start

From the repository root on Windows:

```powershell
.\tools\game_data_designer\start.ps1
```

The launcher uses the installed Podman, starts its existing machine if needed, downloads a pinned official Compose executable into this tool's ignored `.runtime` directory, verifies its SHA-256 checksum, and runs Compose. No Python packages, database services, or Compose executable are installed globally on Windows.

If a Compose provider is already available, the equivalent command is:

```powershell
podman compose -f tools/game_data_designer/compose.yml up --build -d --wait
```

The build installs the Python dependencies inside the image. Startup creates the SQLite database and imports all current `.yml` files beneath `sMPGWM.Game/assets/game_data` only when the database is empty. Restarting or rebuilding keeps existing edits and export versions; it does not reimport source files or produce an export.

Open the interactive REST documentation at **http://127.0.0.1:8766/docs**. The API is bound to the local machine. This increment provides API operations and documentation, without a separate editing frontend.

## Storage

| Location | Purpose |
| --- | --- |
| Podman named volume `designer-data` (prefixed by the Compose project) | SQLite database at `/data/designer.sqlite3` |
| `sMPGWM.Game/assets/game_data` → `/seed` | Read-only initial import source |
| `tools/game_data_designer/exports` → `/exports` | Exported version folders available on Windows |

The database stores editable documents, indexed records and references, imported schemas, and original source bytes. Imported schemas are enforced by a SQLite `CHECK` calling the registered Python JSON Schema validator. Foreign keys and unique indices protect the reference index. Use the REST API for writes so document updates and reference index updates remain one transaction.

Validation covers the existing schemas, duplicate identifiers, and known references. Gameplay-specific rules such as effect cycles, equipment compatibility, or resource-pool semantics remain the responsibility of the game's startup validation. Fields with no current schema do not gain invented gameplay rules.

## REST operations

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/health` | Readiness and database status |
| GET | `/documents` | List imported documents |
| GET | `/document?path=ship_definitions.yml` | Read a document |
| PUT | `/document?path=ship_definitions.yml` | Replace a document using its JSON representation |
| GET | `/records?document=ship_definitions.yml` | List individually editable records and their internal IDs |
| POST | `/records` | Add a record with `{ "document": "...", "value": { ... } }` |
| PUT | `/records/{id}` | Replace a record; update known references if its public identifier changes |
| DELETE | `/records/{id}` | Delete an unreferenced record |
| GET | `/exports` | List successful exports |
| POST | `/exports` | Explicitly generate a versioned YAML export |

Record IDs are internal database IDs. Use record updates for renames so known references are updated with the record. A whole-document update is useful for settings and nested structures but is not a substitute for the record rename operation. Creating a record in a document with multiple collections also requires the `collection` field.

Example: read the ships through PowerShell:

```powershell
Invoke-RestMethod 'http://127.0.0.1:8766/records?document=ship_definitions.yml'
```

## Explicit exports

CRUD and startup never create YAML. Request an export through REST:

```powershell
Invoke-RestMethod -Method Post -Uri 'http://127.0.0.1:8766/exports' `
    -ContentType 'application/json' -Body '{"major":false}'
```

The first successful export creates `exports/game_date_v1.0`. Subsequent requests increment the minor version: `1.1`, `1.2`, and so on. Set `"major":true` to advance the major version and reset the minor version, for example `1.2` → `2.0`. The first export is always `1.0`.

The release version belongs to the export folder, independently of `Version` values within YAML documents. Those internal values remain unchanged. The existing relative folders and filenames are preserved, including schema files.

An initial export before editing reproduces all imported YAML files byte for byte, including comments, quoting, spacing, and line endings. Unchanged files continue to use their original bytes; edited files are serialized from their current data and may have different formatting. Export uses the database snapshot, not a fresh copy from the source directory.

Exports never overwrite the game's source files or previous export folders. A failed export does not publish an incomplete version or advance the version counter. Review and copy the exported files into the game when ready.

## Operations and tests

The launcher also accepts Compose commands:

```powershell
.\tools\game_data_designer\start.ps1 logs --tail 100
.\tools\game_data_designer\start.ps1 down
.\tools\game_data_designer\start.ps1 up --build -d --wait
.\tools\game_data_designer\start.ps1 run --rm designer python -m unittest discover -s tools/game_data_designer/tests -v
```

Tests run inside the image and use temporary databases and export folders. Stopping with `down` preserves the named volume. Removing the volume discards authored data and export history; keep it when rebuilding. Source YAML changes are intentionally not synchronized over an existing authored database.

The Compose provider is [Docker Compose v5.8.1](https://github.com/docker/compose/releases/tag/v5.8.1), used through [Podman's Compose integration](https://docs.podman.io/en/latest/markdown/podman-compose.1.html). The application itself runs entirely in the container.
