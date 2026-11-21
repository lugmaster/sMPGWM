# Asteroid Atlas Workshop

## Local browser workflow

Double-click `start_web.cmd`. It starts the Python backend and opens
**http://127.0.0.1:8770**. Keep its console open while using the workshop; stop it
with Ctrl+C when finished. The launcher uses Blender 5.3's bundled Python and the
local Pillow dependency.

In the browser, choose the asteroid count, rotation-frame count, frame resolution,
export variants, seeds, template, margins, attachment counts/scales, and rotation
mode. **Run batch** starts Blender in the background, shows progress and a render
log, then displays the assembled atlas. You can cancel an active batch, select a
recent batch, and download its atlas PNG and frame-index JSON. Only one batch runs
at a time; Blender has a 30-minute render timeout.

The default browser batch contains one rock with all 17 variants, each with eight
64 x 64 frames: **136 frames in one 768 x 768 atlas**. Automatic packing uses a
12 x 12 grid, leaving unused cells transparent. Choose an explicit column count
to control the atlas layout. Each rotation sequence is packed consecutively in
row-major order and may continue onto the next row.

The atlas includes every animation frame for every asteroid variant, rather than
only their first-frame previews. `atlas.json` records each frame's asteroid index,
variant, zero-based animation frame index, `x`, `y`, `width`, `height`, and seeds.
Coordinates are in pixels from the atlas's top-left corner. The JSON also records
the atlas dimensions, cell size, layout, and effective batch settings.

Fixed seeds reproduce a batch with the same settings and assets. A blank seed is
randomized once at submission and saved as an effective seed for replay. Within a
browser batch, style and spin seeds stay fixed while each additional asteroid
receives a deterministically derived shape seed. This creates different rocks
without changing the selected visual style. This behavior differs from running
the standalone Blender script with fixed seeds, which repeats the same rock.

### Ore and crystal material presets

Use the batch's **Material preset** selector to choose a saved palette, or click
**Edit / create preset** to create one. Each preset contains settings for the
eight existing ore families and eight existing crystal families. The editor has
separate **Ores** and **Crystals** tabs.

1. Turn off **Original** for a family you want to recolor.
2. Choose its color, brightness, and roughness. Lower roughness gives more shine.
   Ore recoloring retains the source texture's surface detail; crystal colors
   replace the material's base color.
3. Enter a preset name and click **Save as new**. The saved preset is selected for
   the batch. Use **Save preset** when updating an existing custom preset.
4. Click **Run batch** to apply that saved revision.

**Original materials** is a protected preset that preserves all source materials.
Create a named copy to customize it. Each family can independently keep its
original material. These controls affect attachments, leaving the plain rock
unchanged. Pixel-art appearances can remap the selected colors to their limited
palette; use the original-material appearance when inspecting custom colors.

Unsaved editor changes are a draft and are not applied to batches. Saving an
existing preset creates a new immutable revision. The batch selector identifies
the saved revision, and each batch freezes its selected preset when submitted.
Editing the library afterward cannot change a queued batch or an existing atlas.

Custom presets are stored in the tracked `material_presets/<id>/` directory:
`preset.json` points to the current revision, while `revisions/000001.json` and
later files retain the complete saved versions. Preset IDs and revisions are
part of the batch settings. A complete snapshot is also copied into `job.json`,
`request.json`, `rendered/render_manifest.json`, and `atlas.json`; the renderer
uses that snapshot rather than reading the live library.

This editor customizes the existing eight ore and eight crystal families. Adding
ten or another arbitrary number of resource families is not implemented yet.

Completed and failed batch records are kept in the ignored `batches/<id>/` folder:

- `request.json`: resolved settings and per-asteroid seeds.
- `job.json`: saved status, progress, settings, and output links.
- `blender.log`: the full render log.
- `rendered/`: generator images and its render manifest.
- `atlas.png` and `atlas.json`: the assembled atlas and frame index, available after
  successful completion.

The backend invokes the external `asteroid_generator.py` through `batch_runner.py`
with validated per-run parameters. It reads the Blender project but does not save
it or modify its embedded script settings. Changes to the external script take
effect on the next browser run without reopening Blender.

Requests are limited to 4,096 exported frames, 8,192 pixels per atlas side, and
16,777,216 atlas pixels. Oversized requests are rejected before rendering. The
server binds to loopback and accepts only local browser requests.

To launch manually from this directory with a Python installation that has Pillow:

```powershell
python serve.py --no-open --port 8770
```

`--no-open` suppresses automatic browser opening. Use `--blender "C:\path\to\blender.exe"`
or the `ASTEROID_BLENDER` environment variable to override Blender detection. The
`start_web.cmd` launcher currently points to the installed Blender 5.3 Python;
edit that launcher path if the installation moves.

The local JSON API is:

| Endpoint | Purpose |
| --- | --- |
| `GET /api/config` | Defaults, dependency readiness, and limits. |
| `GET /api/material-presets` | List saved material presets and their current revisions. |
| `GET /api/material-presets/<id>?revision=N` | Load a saved revision; omit the revision or use `0` for the latest. |
| `POST /api/material-presets` | Create a preset or publish a new revision. |
| `POST /api/jobs` | Submit a JSON settings object. |
| `GET /api/jobs` | Recent saved batches. |
| `GET /api/jobs/<id>` | Batch status, progress, log, and result. |
| `POST /api/jobs/<id>/cancel` | Cancel a batch with an empty JSON object `{}`. |
| `GET /files/<id>/atlas.png` | Download a completed atlas. |
| `GET /files/<id>/atlas.json` | Download its frame index. |

POST requests require `Content-Type: application/json`.

A material-preset save contains `id` (`null` for a new preset), `base_revision`
(`0` for new, otherwise the loaded revision), `name`, and a `materials` object.
Each of the sixteen family entries contains `use_original`, a `#RRGGBB` `color`,
`brightness` from 0.1 to 2, and `roughness` from 0 to 1. A stale base revision is
rejected so concurrent edits cannot silently overwrite one another. Batch
requests select a preset with `material_preset_id` and `material_preset_revision`.

## Standalone Blender workflow

Double-click `open_blender.cmd` to open `asteroid_workshop.blend` in Blender 5.3.
Select the **Scripting** workspace and the `asteroid_generator.py` text in the
Text Editor. Adjust its configuration, then press **Alt+P** with the mouse over
the Text Editor (or click Run Script).

The current setup generates one asteroid and exports 17 matching variants in one
run: a plain asteroid, eight ore types (`Ore1` through `Ore8`), and eight crystal
types (Black, Blue, Green, Orange, Purple, Red, White, and Yellow). Every variant
uses the same base mesh, rock material, and animation. Each has eight 64 x 64 px
frames and a 512 x 64 px horizontal spritesheet.

`EXPORT_ALL_PROP_TYPES = True` exports the plain version and every child
collection of `Props`, in sorted family order. Empty families are rejected.
This mode takes precedence over
`EXPORT_PROP_PAIR`. An internal render with all attachments visible establishes
shared framing; it is not exported. `SCALE_TO_FIT = True` fits that combined
silhouette with a 2 px target margin, then every individual variant keeps the
same scale and frame size. Attachments can cast shadows, so shading can differ
between variants.

All-types mode preserves each attachment family's original material. Current
attachment settings use `PROP_COUNT_MIN = 8`, `PROP_COUNT_MAX = 16`,
`PROP_SCALE_MIN = 0.8`, and `PROP_SCALE_MAX = 1.2` to make chunks more visible at
64 px. These remain editable settings. Their exact appearance depends on the
source models and materials; the different ore families need not have strongly
contrasting colors. The default template is `realistic`. Pixel-art templates
preserve the selected `RESOLUTION_MAX` while applying palette and edge processing.

The fixed seeds are `STYLE_SEED = 12346`, `SHAPE_SEED = 23456`, and
`SPIN_SEED = 34567`. Keep these seeds and other settings unchanged to repeat the
batch. Change the shape seed for a different rock, or the style seed for a
different rock appearance. All-types mode still exports every attachment family.
Set seeds to `None` for random choices; the variants for each asteroid still share
one generated rock. With all seeds fixed,
increasing `ASTEROID_COUNT` produces duplicates, each with its own indexed files.

Set `EXPORT_ALL_PROP_TYPES = False` and `EXPORT_PROP_PAIR = True` to export only
one randomly selected attachment family and its matching plain version. Disable
both flags for one export per asteroid, governed by `PROP_CHANCE` (`0.0` for plain
rocks, `1.0` for attachments). Use all-types or pair mode for comparisons:
separate generation with different attachment chances can change the material
selection and framing.

Set `CREATE_ASTEROIDS_ONLY = True` to generate meshes without rendering; the
all-types and pair export modes do not apply. After an all-types export, the
viewport shows the plain rock with its generated attachment copies hidden.
The script replaces its generated objects on
subsequent runs; keep unrelated models in separate Blender files.

Output is in `generated_asteroids`: open the timestamped HTML preview in a browser.
Each variant produces a standalone first-frame PNG (`sprite_...`), a horizontal
spritesheet (`spritesheet_...`), and an animated PNG (`animation_...`). Filenames
include the asteroid index, variant name, and seeds. The preview labels each
variant so the families can be compared together.

Save the Blender file to retain edits to its embedded script. The external
`asteroid_generator.py` is a separate copy; edits do not synchronize automatically.
Keep the working blend in this directory so relative dependency paths resolve.
For Git tracking, save/export Blender text edits to the external script before
committing; `.blend` files are currently ignored.

## Local setup

- Source: https://github.com/Donitzo/procedural-asteroid-generator (MIT).
- `upstream/` preserves the downloaded project, textures, palettes, license,
  and attribution. Refer to its README for texture and palette credits.
- `extra_mesh_objects/` contains Extra Mesh Objects 0.4.1 from
  https://extensions.blender.org/add-ons/extra-mesh-objects/ (GPL-3.0-or-later
  per its manifest).
- `python_deps/` contains Pillow 13.0.0 for Blender's Python 3.13.
- Dependencies load only in the running Blender process, without modifying
  Blender's global installation or saved preferences.
- The local generator changes upstream float seed bounds to integers and uses
  Blender 5.3's action channel bags instead of the removed action `fcurves` API.
- Downloads, working blends, and generated output are ignored by Git. Preserve
  these local folders when moving this setup to another machine.

Verified on 2026-11-21 with Blender 5.3: two all-types runs each produced all 17
variants and 51 PNG files. Checks confirmed 64 x 64 stills and eight-frame APNGs,
512 x 64 spritesheets, nonempty frames with transparent borders, and first-frame
stills matching their APNGs. Runtime checks confirmed the same base mesh, material,
scale, and rotation, with only the requested family's copies visible. All 51 files
had identical decoded pixels on the repeat run. Every family differed visibly
from plain in pixel comparison; plain, Ore5, and BlueCrystal were also inspected
visually. Large standalone batches and other standalone templates have not been
verified.

Backend verification: 26 tests passed for configuration, material presets,
revision snapshots, atlas packing, and HTTP
behavior. Actual HTTP checks verified cancellation and a two-asteroid,
two-frame plain Sweetie batch at 64 px. A real Edge browser run rendered two
asteroids with all 17 variants and four frames each: 136 frames in one 768 x 768
atlas. Desktop and 390 px mobile checks passed, including PNG download, zoom,
history selection, cancellation, size-limit validation, and no JavaScript errors.
The launcher's bundled Python also passed the backend import check.
Custom material verification also passed in Edge: create, reload, update, discard
unsaved edits, and select a historical preset revision at desktop and 390 px mobile
widths. A real all-types render changed Ore5 and BlueCrystal colors; pixel comparison
confirmed every other variant, including plain, stayed identical to the original
materials render. Saving revision two during the run left revision one in the batch
and atlas metadata. The source Blender file's checksum stayed unchanged. The saved
`Copper & cobalt` preset is available as an editable example.

This is a standalone asset-authoring tool. It does not add asteroid recipes to
Universe Workshop or modify its collection, selection, or export contracts.
