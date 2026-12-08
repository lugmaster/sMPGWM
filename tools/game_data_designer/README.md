# Game Data Designer

Local browser frontend and Python REST API with an embedded SQLite database for authoring the bundled game data. Everything is served by one Podman container. The game continues to load YAML.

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

Open the designer at **http://127.0.0.1:8766/**. Interactive REST documentation remains at **http://127.0.0.1:8766/docs**. Both are bound to the local machine. Frontend assets and the schema validator are bundled locally; the browser needs no CDN or internet access.

## Node browser and creation

An **entity** in this UI is a YAML data file. Select one to show its entries horizontally across the board. Drag the grid or middle-drag to pan, use the mouse wheel over the grid to zoom, or use the toolbar. Fields and relationships scroll inside long nodes; Ctrl+wheel zooms over a node. Keyboard controls on the board are arrow keys to pan, `+`/`-` to zoom, and `0` to reset.

Expand a relationship to show its target below the parent. Products and materials also show **Produced by** links, so a crafting recipe can be followed through required materials and their recipes to resources. Repeated entries share a draft. Cyclic branches stop at a link back to the earlier occurrence.

**Create entry** opens a schema-driven form. Required fields, enums, numeric bounds, nested values, and variants come from the YAML schemas. References use dropdowns. Submit saves the entry to SQLite immediately but does not export or refresh the board. Hit **Refresh** to fetch it. Settings-only documents, such as universe settings, are edited through their existing node.

## Drafts, refresh, and commit

Inline edits become browser-local drafts. Changing entity selection or collapsing nodes keeps them. Drafts survive closing/reopening the browser, have no automatic expiry, and are scoped to this database's identity. Clearing browser site storage deletes local drafts. No UI entry deletion is provided.

**Refresh** keeps expanded branches, pan, zoom, and drafts. Missing saved entries disappear from the graph; any draft for a missing entry remains in the Drafts dialog for inspection/discard. A saved entry that changed since drafting creates a conflict. The dialog shows the original, draft, and current saved values; choose **Keep my draft** or **Use current saved entry** for that whole entry before committing.

**Commit drafts** saves every pending draft together and creates one minor-version export. Invalid drafts or unresolved conflicts block committing. Every saved-data change advances a dataset revision. If another operation changed the database since the board loaded, the backend rejects the entire commit with **Stale data found — hit Refresh!** Nothing is partially saved, and drafts stay in the browser. Locally known stale boards show this message and disable Commit until refreshed. New drafts may still be edited while stale.

Commit publishes a complete export before atomically applying its candidate data and revision. Failed pre-publication exports leave authored data unchanged. A process interruption after publication leaves a durable pending operation that startup verifies and completes. An ambiguous failed response retains browser drafts; Refresh reconciles them against saved data. When several browser tabs are open, successful commits clear only the submitted draft values, preserving drafts added or changed by another tab.

## Restore a fallback

Choose **Restore export**, select a `game_date_v<major>.<minor>` folder, and confirm replacement of the currently saved data. Restore validates the complete file set, current schemas, identifiers, and references before making changes. Known exports are also checked against their recorded hashes. Invalid or incomplete folders leave the database untouched.

Restore replaces authored data and advances the dataset revision. It does not create an export or rewind export history. For example, restoring `1.0` after exporting `1.2` means the next commit exports `1.3`. Browser drafts remain local; Refresh afterward to load restored entries and resolve any conflicts. Export folders must use the current schema format; restore does not migrate old formats.

To use a copied backup, place its complete version folder under `tools/game_data_designer/exports`. It appears in the restore picker even if this database has no export-history record for it. Restoring a copied higher version establishes a version floor so subsequent exports advance beyond it. This restores game data, not the database's internal record IDs or local browser drafts.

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
| GET | `/designer/snapshot` | Consistent data revision, schemas, records, and reference metadata |
| POST | `/designer/validate` | Validate a full document without saving |
| POST | `/designer/commit` | Commit all drafts and export once, guarded by database identity/revision |
| GET | `/designer/restore-options` | List available version folders |
| POST | `/designer/restore` | Restore a folder, guarded by database identity/revision |

Record IDs are internal database IDs. Use record updates for renames so known references are updated with the record. A whole-document update is useful for settings and nested structures but is not a substitute for the record rename operation. Creating a record in a document with multiple collections also requires the `collection` field.

Example: read the ships through PowerShell:

```powershell
Invoke-RestMethod 'http://127.0.0.1:8766/records?document=ship_definitions.yml'
```

## Explicit exports

Individual CRUD calls and startup never create YAML. Click **Export current state** to export all saved entries, including newly created entries, to the next minor version. The button works with zero drafts and updates the displayed export version when finished. If drafts are pending, use **Commit drafts** to save and export them together; **Export current state** stays disabled until those drafts are committed or discarded. Each click creates a complete version folder under `tools/game_data_designer/exports`.

To export saved data through REST:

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

Pure frontend logic tests use Node's built-in runner (Node is not required by the app):

```text
node --test tools/game_data_designer/tests/test_drafts.mjs tools/game_data_designer/tests/test_forms.mjs tools/game_data_designer/tests/test_graph.mjs
```

`tests/browser_smoke.py` and `tests/browser_forms.py` run Chromium against their own temporary databases on ports 8767/8768. They require Playwright 1.64.1 with its Chromium browser and the application requirements. They were verified in the official `mcr.microsoft.com/playwright/python:v1.64.1-noble` container, mounting this tool at `/app/tools/game_data_designer` and game data read-only at `/seed`, with `DESIGNER_SEED=/seed`. These checks never mutate the live database. Screenshots from the smoke test go to `BROWSER_OUTPUT` (default `/results`).

The Compose provider is [Docker Compose v5.8.1](https://github.com/docker/compose/releases/tag/v5.8.1), used through [Podman's Compose integration](https://docs.podman.io/en/latest/markdown/podman-compose.1.html). The application itself runs entirely in the container.
