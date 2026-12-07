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

**Appearance options** shows the controls supported by the selected appearance.
Original materials offers antialiasing. Pixel-art appearances offer palette mapping,
edge trimming (0–4 pixels), and up to four outline colors, ordered from the inner
edge outward. Every color adds a one-pixel ring before palette mapping; the palette
can remap the chosen color. Dusty Space defaults to black then white: remove the
white color to keep only the black outline, or remove all colors for no outline.
Pixel-art appearances also enable **Keep custom ore & crystal colors** by default
when palette mapping is enabled. Turn off **Original** on an ore or crystal and
choose its hex color in the material editor. The rock and outlines still use the
appearance palette; custom attachments keep their rendered colors, reduced to
eight shaded tones shared across the rotation. Lighting, brightness, and roughness
still affect these colors. Ores and crystals with **Original** enabled continue
to use the appearance palette. Disable this option to map the entire sprite to
the appearance palette. Custom materials require an additional mask render to
separate their visible pixels from the rock, so these variants take longer to render.

All appearances offer optional alpha clipping and a median smoothing filter.
Frame margin remains under **Attachments & atlas layout**; frames always fit the
selected cell dimensions.

Appearance defaults are supplied by the backend. Effective appearance settings
are saved with each batch and reused by bulk requests and history selection.
Changing these controls affects new renders; existing atlas images are unchanged.

**Frame size** offers square 32 x 32, 64 x 64, 128 x 128, and 256 x 256 cells,
plus **64 x 128** (portrait) and **128 x 64** (landscape). Sizes are width x height.
Rectangular frames preserve the asteroid's proportions and fit the complete
rotation inside both dimensions; they do not stretch the rendered image. Stills,
animated PNGs, horizontal spritesheets, and the atlas all use the chosen cell size.

The default browser batch contains one rock with all 17 variants, each with eight
64 x 64 frames: **136 frames in one 768 x 768 atlas**. Automatic packing uses a
12 x 12 grid, leaving unused cells transparent. Choose an explicit column count
to control the atlas layout. Each rotation sequence is packed consecutively in
row-major order and may continue onto the next row. All-variant atlases group
plain rocks first, then ores, then crystals, with families sorted within each group.

The atlas includes every animation frame for every asteroid variant, rather than
only their first-frame previews. `atlas.json` records each frame's asteroid index,
variant, stable `material_id`, `source_family`, zero-based animation frame index,
`x`, `y`, `width`, `height`, and seeds.
Coordinates are in pixels from the atlas's top-left corner. The JSON also records
the atlas dimensions, cell size, layout, and effective batch settings. Existing
square exports retain schema version 1 and `frame_size`. Rectangular render
manifests and atlas JSON use schema version 2 with separate `frame_width` and
`frame_height` fields instead of `frame_size`. Frame rectangles always contain
explicit `width` and `height`. Existing square batches remain readable.
Pixel-art stills and spritesheets now explicitly write PNG transparency metadata,
so their backgrounds stay transparent when reloaded and assembled into the atlas.

Fixed seeds reproduce a batch with the same settings and assets. A blank seed is
randomized once at submission and saved as an effective seed for replay. Within a
browser batch, style and spin seeds stay fixed while each additional asteroid
receives a deterministically derived shape seed. This creates different rocks
without changing the selected visual style. This behavior differs from running
the standalone Blender script with fixed seeds, which repeats the same rock.

Rock appearance and attachment selection use separate random sequences. With the
same seeds and render settings, changing a material preset's entries, source
shapes, or colors keeps the base rock's texture, mesh, rotation, and framing stable.
Each source attachment family has repeatable placements that are reused by preset
entries referencing that family. Unchanged entries therefore keep their geometry
when other entries are added or removed.

Framing uses an opaque reference render containing the full built-in attachment
library, independent of the selected preset. This reserves room for every supported
source shape and keeps even plain-only exports at the same scale. Reference
attachments are hidden in the exported images. Changing the attachment count/scale
settings, frame dimensions, margin, rotation settings, or source assets can still
change framing. Attachments can cast shadows on decorated rocks.

This changes the seed-to-output mapping from earlier generator versions; old seed
triplets may produce a different texture or framing. There is no legacy seed mode.

### Bulk runs for visual selection

Use **Explore many batches** in the workshop to choose a saved `request.json`, set the number
of batches (1 to 500; default 500), and queue the run. For example, choose
`batches/84f4d954bbcf4458ac2e902fc640a7b1/request.json` to reuse its four asteroids,
eight 64 x 64 views, material preset revision 6, and compound settings. The file's
embedded material preset is frozen for the entire run; changing the preset library
does not change queued batches. Settings in the ordinary batch form do not override
the imported request.

Each batch gets random shape, style, and spin master seeds. The existing seed
derivation still gives each additional asteroid its own shape while sharing style
and spin within a batch. All resulting `(style, shape, spin)` combinations are
checked for duplicates against the run, the imported request, and saved batches
known to this server. A collision is redrawn. The request's compound seed stays
fixed across all batches; a blank compound seed is randomized once for the run.
The example request uses compound seed `1703693642`.

Batches render sequentially through the normal Blender and compound pipeline.
Every result uses the existing `batches/<id>/` structure and normal atlas formats.
Only `bulk_run_id` and the one-based `bulk_index` are added to `job.json` for
grouping. The run selector and paginated batch browser let you browse every batch,
including those beyond the latest 50, with the normal/compound preview and downloads.

Keep the workshop server running while the queue processes; the browser can be
closed and reopened. Cancelling the run cancels its active and queued batches and
keeps finished outputs. Cancelling an individual batch skips only that batch.
A failed batch does not stop the rest of the queue. After a server interruption,
unfinished batches are marked failed on startup; queues do not automatically resume.

The bulk API accepts `POST /api/bulk-runs` with
`{"request": <contents of request.json>, "count": 500}`. Read progress through
`GET /api/bulk-runs` or `GET /api/bulk-runs/<id>` and cancel with
`POST /api/bulk-runs/<id>/cancel` and `{}`. Browse a run with
`GET /api/jobs?bulk_run_id=<id>&offset=0&limit=50`; the response includes `total`,
`offset`, and `limit`. Limits range from 1 to 100. Filtered results use batch order;
unfiltered results show newest batches first.

### Ore and crystal material presets

Use the batch's **Material preset** selector to choose a saved palette, or click
**Edit / create preset** to create one. The editor has separate **Ores** and
**Crystals** tabs, with **Add ore**, **Add crystal**, and per-entry **Remove**
buttons. A preset can contain zero to 64 entries in any mix. The protected
default still contains the original eight ores and eight crystals.

1. Add or remove entries to choose the ores and crystals in the preset. Each
   entry uses one of the existing source shapes; multiple entries can reuse a
   shape with different names and colors. Turn off **Original** to recolor it.
2. Set its **Export name** to name the generated files and atlas variants (letters,
   digits, underscores and hyphens). Internal source families remain stable.
   Choose its color and brightness. **Original roughness** stays enabled by default,
   preserving the source material's roughness value or texture connections while
   recoloring. Disable it to set roughness explicitly; lower values give more shine.
   Ore recoloring retains the source texture's surface detail; crystal colors
   replace the material's base color.
3. Enter a preset name and click **Save as new**. The saved preset is selected for
   the batch. Use **Save preset** when updating an existing custom preset.
4. Click **Run batch** to apply that saved revision.

**Original materials** is a protected preset that preserves all source materials.
Create a named copy to customize it. Each family can independently keep its
original material. Material overrides affect attachments, leaving the base rock
material unchanged. With a pixel-art appearance, enable **Keep custom ore & crystal
colors** to retain custom colors while keeping the base rock in the selected palette.

Unsaved editor changes are a draft and are not applied to batches. Saving an
existing preset creates a new immutable revision. The batch selector identifies
the saved revision, and each batch freezes its selected preset when submitted.
Editing the library afterward cannot change a queued batch or an existing atlas.
Existing saved roughness numbers are retained. Presets without the new roughness
choice use source roughness when rendered again; existing exported images are
unchanged. Disable Original roughness and save a new revision to apply a stored
numeric roughness value.

Custom presets are stored in the tracked `material_presets/<id>/` directory:
`preset.json` points to the current revision, while `revisions/000001.json` and
later files retain the complete saved versions. Preset IDs and revisions are
part of the batch settings. A complete snapshot is also copied into `job.json`,
`request.json`, `rendered/render_manifest.json`, and `atlas.json`; the renderer
uses that snapshot rather than reading the live library.

In the all-variants mode, a preset with **2 ores and 3 crystals** exports
**6 variants per asteroid**: plain, two ores, and three crystals. Batch estimates,
progress, and size limits use the saved preset's actual entry count. Pair mode
chooses one entry from the preset; an empty preset exports only the plain rock
in both all-variants and pair modes. Plain-only mode always exports one variant.
Adding or removing entries creates a new saved revision and leaves old revisions
and batches unchanged. Existing presets continue to load without migration.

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

POST requests require `Content-Type: application/json`. Batch `resolution` remains
an integer (`32`, `64`, `128`, or `256`) for square frames, or the string
`"64x128"` / `"128x64"` for rectangular frames.

A material-preset save contains `id` (`null` for a new preset), `base_revision`
(`0` for new, otherwise the loaded revision), `name`, and a `materials` object.
The materials object contains up to 64 entries keyed by stable IDs. Existing
family names remain valid IDs; additional entries use `OreN` or `CrystalN` IDs
with a positive integer suffix and a `source_family` from the original sixteen
families. Every entry contains `use_original`, a `#RRGGBB` `color`, `brightness`
from 0.1 to 2, and `roughness` from 0 to 1; `name` sets its export name. An omitted
`source_family` defaults to the entry ID for existing families. Optional
`use_original_roughness` defaults to `true`; set it to `false` to apply the numeric
roughness when recoloring. A stale base
revision is rejected so concurrent edits cannot overwrite one another. Batch
requests select a preset with `material_preset_id` and `material_preset_revision`.

## Compound asteroids from an existing atlas

`compound_atlas.py` reads an existing batch's atlas PNG and JSON frame map and
creates a separate compound atlas. It uses Python and Pillow; Blender is not
needed. Run it from the repository root:

```powershell
python tools/asteroid_generator/compound_atlas.py tools/asteroid_generator/batches/<batch-id> --seed 42
```

The input may be a batch directory, its `atlas.json`, or its `atlas.png` with the
matching JSON beside it. Each source rotation frame is treated as a separate
asteroid image. Each asteroid index and material identity needs at least three
distinct rotation frames. Selection is without replacement, so an individual
double or triple never repeats a source frame or combines different asteroid
indices. A group with fewer than three frames is rejected.

For each asteroid index and material identity, the script selects three source
frames deterministically from the seed and makes
**three doubles** (one for each pair, including horizontal and vertical layouts)
and **two triples** with different L-shaped orientations. It combines only images
of the same variant and produces **five static compound images per asteroid index and material identity**.
Components move together until their opaque silhouettes overlap. The joining
contours are softened locally; outer silhouettes stay crisp.

The source frame dimensions define one grid cell. With 64 x 64 source frames,
a horizontal double is **128 x 64**, a vertical double is **64 x 128**, and a
triple has a **128 x 128** bounding rectangle with **three occupied cells**. Its
fourth cell contains no pixels belonging to that triple. Packing can place a
neighbor in that corner to reduce unused space. Finished triples are rotated
losslessly by 0, 90, 180, or 270 degrees for square cells, and by 0 or 180 degrees
for rectangular cells. Source images are never resized or stretched.

Packing tries triples first, grouped double orientations, and the original order,
plus nearby widths when
columns are automatic. It retains the previous rectangular layout as a fallback
and chooses the smallest valid atlas, with deterministic tie-breaking. Explicit
columns remain fixed. Two complementary triples can occupy six cells instead of
the eight reserved by two separate rectangles.

Output defaults to `<batch-directory>/compounds/seed-42/atlas.png` and
`atlas.json` for seed 42. The JSON records each compound's source asteroid and
frame indices, component offsets, orientation, occupied grid cells, and image
rectangle. New compound exports use schema 3 and
`packing_version: rotated-occupied-cells-v1`. Compound `shape` and `source_offsets`
still describe construction before packing. Each frame records clockwise
`rotation_degrees`, rotated `local_occupied_cells`, and absolute atlas
`occupied_cells`.

Bounding rectangles may overlap, but occupied cells never do. **Extract only a
frame's owned cells:** cropping its entire rectangle can include a neighboring
sprite. The helper restores transparent corners and can undo the packing rotation:

```python
import json
from pathlib import Path
from PIL import Image
from compound_atlas import extract_compound_frame

output = Path("path/to/compound/output")
metadata = json.loads((output / "atlas.json").read_text(encoding="utf-8"))
with Image.open(output / "atlas.png") as atlas:
    sprite = extract_compound_frame(
        atlas, metadata["frames"][0],
        metadata["gridcell_width"], metadata["gridcell_height"],
        restore_orientation=True,
    )
    sprite.save("compound.png")
    sprite.close()
```

Run this Python example with `tools/asteroid_generator` on the module search path.
Omit `restore_orientation=True` to keep the packed orientation. The helper also
supports legacy rectangle-only frames. The input batch stays unchanged. Existing
output files are not overwritten; choose another output directory or seed for a
new run.

| Option | Purpose |
| --- | --- |
| `--output <directory>` | Choose the output directory. |
| `--seed <integer>` | Reproduce source selection and layouts; default `0`. |
| `--columns <integer>` | Atlas width in source grid cells; default `0` chooses automatically. |
| `--seam-blur <pixels>` | Joining-contour blur radius, from `0` to `8`; default `3.0` reference pixels at a 64-pixel cell. |
| `--overlap <fraction>` | Minimum overlapping opaque area relative to the smaller source; default `0.25`, maximum `0.5`. |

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
`EXPORT_PROP_PAIR`. An internal render of the full source attachment library establishes
shared framing in every export mode; it is not exported. `SCALE_TO_FIT = True` fits that combined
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
rocks, `1.0` for attachments). Attachment selection and export mode do not change
the base rock's material selection or reference framing.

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

Variable preset verification: 37 backend tests passed, including reduced and
expanded presets, empty presets, exact atlas pixels/order, admission limits, and
revision snapshots. Headless Edge checks at desktop and 390 px widths covered
add/remove, saving two ores plus three crystals, adding beyond eight ores, and
reopening saved revisions. A real Blender render of two ores plus three crystals
produced six variants and 12 frames; entries sharing the same source shape kept
their distinct colors and custom export names.

The opt-in rendering regression checks current seeded repeatability, preset-independent
rock pixels and framing, custom counts/names/colors, and material roughness preservation.
It compares current outputs across presets and export modes rather than matching
an older generator's random sequence.
Run it from the repository root with:

```powershell
python tools/asteroid_generator/tests/verify_default_rendering.py
```

Preset stability verification uses the reported seed triplet and compares 0, 1,
14, and 17 materials, color changes, source geometry changes, empty presets, all
export modes, and rectangular cells with large attachments. It checks identical
plain rocks and unchanged material variants, stable texture/framing, matching
export pixels, and unclipped output:

```powershell
python tools/asteroid_generator/tests/verify_preset_stability.py
```

Rectangular frame verification: 45 backend tests passed. Four real Blender runs
covered both orientations with realistic and pixel-art appearances, verifying
still/APNG/spritesheet/atlas dimensions and visible pixels, frame order, names,
unclipped borders, and consistent proportions. Repeat the rectangular checks with:

```powershell
python tools/asteroid_generator/tests/verify_rectangular_frames.py
```

This is a standalone asset-authoring tool. It does not add asteroid recipes to
Universe Workshop or modify its collection, selection, or export contracts.

New web batches enable compounds by default. Disable **Generate compounds** for
normal-only output or batches with fewer than three rotation frames. Overlap,
seam blur, seam half-width, packing columns and an optional compound seed are
frozen at submission. Normal output remains downloadable while compounds run
and after a compound error. The output tabs select normal or static compound
atlases; selecting historical output does not generate compounds.

Implementation verification (2026-11-21): backend integration and output controls
have been added. Exact compound packing admission before Blender, comprehensive
stage/route regression tests, real browser checks and real-render visual
comparisons remain outstanding. Do not treat these changes as full acceptance
of IMPLEMENTATION_PLAN.md yet.
