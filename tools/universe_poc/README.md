# Universe Workshop

Local authoring and generation tool for sMPGWM's universe prototype, in `tools/universe_poc`. Python handles recipes, geometry and exports; Godot renders PixelPlanets artwork. The tool is separate from the C# game and its networking.

- [Technical reference](TECHNICAL_REFERENCE.md): architecture, schemas, deterministic rules, APIs and maintenance guidance. Use this as context for future development conversations.
- [Implementation plan](IMPLEMENTATION_PLAN.md): design requirements and acceptance criteria.
- [Performance and verification](PERFORMANCE.md): recorded checks, timings and their workload limits.

## Start

From the repository root:

```powershell
python -m pip install -r tools/universe_poc/requirements.txt
python tools/universe_poc/serve.py
```

Alternatively, double-click `tools/universe_poc/start_web.cmd`. Open the localhost URL printed by the server; the default port is 8765. Use `--port 8766` to change it or `--no-open` to suppress automatic browser opening.

Set `source_project` to the PixelPlanets project and `godot_executable` to the local Godot executable in [config.json](config.json). New renders require compatible engine, upstream and adapter fingerprints. Verified cached sources can be reused without the renderer, and completed exports own their images. Engine paths and timeouts stay in local application configuration.

## Create an orb and collection

1. Select **New orb preset**, or use **Load orb preset** to choose an individual saved name and revision. An orb draft is separate from collection membership.
2. Choose a name, body roles, size-types and PixelPlanets type. Every supported scene permits any nonempty combination of Sun, Planet and Moon roles and the four size-types.
3. Review layers, colors, alpha, rotation, lighting and seed salt. Changing type immediately installs its layer and palette defaults and clears draft tuples. **Undo type switch** recovers the preceding draft; switching does not render automatically.
4. Enter a **Preview world seed**, generate nine frames, and accept the desired frame/color tuples. Frame labels are 1 through 9. Generated but unaccepted candidates do not count as saved tuples.
5. **Save orb preset** publishes the individual orb. It needs a valid name, construction, roles, sizes and at least one unique tuple. **Save orb preset as** creates a different semantic identity; its world surfaces may differ.
6. In **Orb preset collection**, choose an **Orb preset** and **Revision**, then use **Add to collection**. This selection is independent of the active orb editor draft. The member table shows each name and pinned revision above its assigned body roles, with read-only size flags and no blank spacer rows. **Delete** on the name/revision row removes the member from this collection draft. **Update** replaces it with the same orb's current saved library revision and refreshes its roles and size flags. Updating excludes unsaved editor changes; deleting leaves the reusable orb intact. **Edit member snapshot** opens an isolated copy; **Extract saved member to orb library** imports its saved revision for reuse.
7. **Save collection** publishes reviewed member pins, excluding unsaved orb edits. An empty or partially covered collection can be saved, but generation requires all 12 role/size combinations. Saving an individual orb never updates collection pins automatically.

The bundled **Default** collection and **Default** universe preset are read-only. Choose another name and Save As to customize either. The default collection contains **Default Sun** (Star) and **Desert** (Terran Dry), each with frames 1, 4 and 7 and actual upstream palettes.

**Adjust all colors** provides shared Hue, Saturation and Value sliders above the palette. They update the normal RGB fields while preserving alpha. Save the resulting color preset and review new tuples as usual; existing tuples keep their colors. Loading a color or orb preset resets the sliders to zero. **Reset HSV** restores the starting RGB colors; manual RGB edits establish a new starting palette. HSV adjustments are editor-only and are never stored as extra preset fields.

## Configure the universe

Save geometry, populations, diameters, orbital spacing and export options independently in **Universe settings**. Size settings are visually grouped into **Ultra Large**, **Large**, **Medium** and **Small**; this grouping does not change stored data.

| Setting | Meaning |
| --- | --- |
| Count | Number of systems in this size category. Ultra-large and large systems are cluster anchors; their combined count must be 1–4. Default retains one ultra-large and three large anchors. |
| Planet Count / Minimum and Maximum | Inclusive random number of planets per system. Equal bounds give a fixed count. |
| Moon Count / Minimum and Maximum | Inclusive random number of moons per planet. Set both to zero for no moons. |
| Sun, Planet and Moon Diameter World | One fixed diameter per role and size category, with no per-body random size variation. |
| System Radius World | Maximum allowed system envelope, not a fixed occupied radius. Actual extent follows the generated orbits, moon envelopes and padding. |

Reducing planet count generally reduces the occupied system footprint without changing body diameters. World dimensions remain unchanged. Default medium planets have diameter 900 world units, with 3-5 planets per medium system and 0-2 moons per planet. Saved universe revisions determine the values used in a run.

Custom presets can use fewer anchors: each anchor gets one cluster in a distinct quadrant, chosen from a shuffled subset when fewer than four are needed. Placement still enforces orbital clearance, world bounds, system gaps and cluster connectivity.

The saved [default_small](universe_presets/5665468499a34c1f951b77cb51628715/preset.json) universe preset uses **96,000 x 54,000** world units, one quarter of Default's area, with **6 systems**: no ultra-large, 1 large, 2 medium and 3 small. It retains Default's body sizes, planet/moon counts and three layouts while using smaller world gaps and margins. Select it under **Universe generation preset** after refreshing the page.

## Generate and reuse

In **Generate universe**, choose exactly two saved inputs: **Orb preset collection** and **Universe generation preset**, with their revisions, plus **World seed**. The backend pins the pair when the job starts. Progress and cancellation are available in the UI.

Generation uses every matching orb preset before allowing repeats. The sun and planets share usage counts within each solar system; each planet's moons have their own counts. When repeats are necessary, generation chooses uniformly among the least-used presets matching the body's role and size. Different frames or colors still count as the same preset. A single matching preset may repeat immediately.

Within the chosen preset, generation picks a least-used frame/color tuple across the entire run, including all systems, suns, planets, moons and layouts. Each preset tracks its own tuple counts: every tuple is used before repeats, and later uses stay balanced. Ties are resolved uniformly from the world seed.

Each semantic orb shares one surface seed throughout a world. Only selected distinct tuples are rendered at 4096 square; each required output diameter is resized from that original and reused across matching bodies and layouts. Three selected frame/color tuples can require three textures at a given diameter. Existing exports remain unchanged; new generations record both exhaustion selection policies. The technical reference explains the cache keys and gameplay-integration boundary.

Completed exports contain originals, derivatives, recipes, selected identities, seed/provenance metadata, layouts, maps, an overview, a catalogue and attribution. View them in the export gallery or under `exports/<run-id>/`. The **Completed world** dropdown shows the completion date/time in your local timezone alongside each hash, newest first. Older exports use the manifest file's modification time when no completion timestamp is recorded.

```powershell
python tools/universe_poc/generate.py --collection COLLECTION_ID --collection-revision REVISION --universe UNIVERSE_ID --universe-revision REVISION --seed 20261120
```

## Verify and maintain

```powershell
cd tools/universe_poc
python -m unittest discover -v
```

Optional browser checks require Playwright and installed Microsoft Edge:

```powershell
python -m pip install playwright
python verify_browser.py
python verify_browser.py --demo
python verify_recipe_pipeline.py
```

`--demo` exercises real nine-frame authoring, saved layers/colors, collection pins and an export. The pipeline verifier checks cold captures, warm reuse, changed diameters and changed seeds. Both renderer checks use 4096-square sources with reduced-resolution, one-layout map exports; they are not full default-workload benchmarks. See [PERFORMANCE.md](PERFORMANCE.md) for recorded evidence.

Keep `orb_presets/`, `orb_collections/` and `universe_presets/` when preserving authored work. `defaults/` holds bundled definitions and attribution. `workspace/`, `cache/` and `diagnostics/` hold working files and verification artifacts; `exports/` holds completed outputs. Legacy conversion and historical extraction are explicit operations documented in the [technical reference](TECHNICAL_REFERENCE.md#historical-data-and-extraction).
