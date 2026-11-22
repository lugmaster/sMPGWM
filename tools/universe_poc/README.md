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

The three tabs retain their workflow: author orb presets and collections, save generation settings, then select a collection/settings pair and generate. Orb authoring, collection membership and revision pins are unchanged.

Generation settings contain five choices, plus a stored generator version:

| Setting | Choices |
| --- | --- |
| Universe size | Small, Medium, Large |
| Planets per solar system | Random, Few (2-3), Average (4-6), Many (7-9) |
| Moons per planet | Random, Few (0-1), Average (1-2), Many (2-4) |
| Small-system abundance | Random, Few, Average, Many; ranges below |
| Placement | Clustered centres or Isolated |

| Universe | Required larger systems | Few small | Average small | Many small |
| --- | --- | --- | --- | --- |
| Small | 1 medium | 2-3 | 4-5 | 6-8 |
| Medium | 1 large, 2 medium | 4-6 | 7-9 | 10-12 |
| Large | 1 ultra-large, 3 large, 5 medium | 6-9 | 10-14 | 15-20 |

Random independently chooses an equally likely abundance level per solar system for planets and per planet for moons. Small-system abundance is chosen once per universe. Counts are then sampled inclusively within that level's range.

Each system tier has fixed sun/planet/moon diameters and fixed orbital lanes. Its actual border follows the last occupied planet orbit, including that planet's actual moon envelope and a small clearance. Empty orbital lanes do not enlarge the system. The settings-derived maximum footprint is only a placement budget. The internal versioned configuration determines the map budget and spacing; these are not editable controls. Systems are placed biggest first. Small-system targets may be reduced to fit, but the selected range's minimum is mandatory. Invalid layouts are never published.

Clustered placement restores the earlier organic compounds: anchors occupy seeded random positions in shuffled quadrants, small-system populations vary between clusters, and neighbors use variable spacing and asymmetric shapes. Members can cross quadrant boundaries while larger inter-cluster gaps keep compounds separate. Small and Medium universes use one compound; Large uses four anchored by its ultra-large and large systems. Isolated placement maximizes minimum separation over deterministic candidate positions without cluster membership constraints. Medium/large pairs require at least 14,000 world units between borders; large/large pairs require 36,000 (ultra-large counts as large). In Clustered mode, each small system attaches near the nearest feasible medium in its assigned cluster, preferring a 3,500-7,500-unit border gap. Crowded placements can use a bounded gap up to 24,000; large/ultra-large systems are the fallback when medium placements are blocked. Nearest is measured by border clearance; small systems never attract other small systems. Isolated mode keeps its separation strategy while applying the larger pair clearances.

Only the current generation rules are supported. Older generation presets are omitted from the selector and cannot be replayed or upgraded. Create new generation settings from Default. Orb presets, collections and their assets are preserved. The same current collection/settings/seed triplet reproduces the same universe independently of batch history or cache state.

## Generate and reuse

In **Generate universe**, choose exactly two saved inputs: **Orb preset collection** and **Universe generation preset**, with their revisions, plus **World seed** and **Number of outputs** (1-20). The backend pins the pair when the job starts. Each output is an independent universe using seed S, S+1, and so on; the same triplet reproduces it on its own. Output count never changes earlier worlds. Progress and cancellation are available in the UI.

Generation uses every matching orb preset before allowing repeats. The sun and planets share usage counts within each solar system; each planet's moons have their own counts. When repeats are necessary, generation chooses uniformly among the least-used presets matching the body's role and size. Different frames or colors still count as the same preset. A single matching preset may repeat immediately.

Within the chosen preset, generation picks a least-used frame/color tuple across one universe, including all systems, suns, planets and moons. Every batch output starts with fresh usage counts. Each preset tracks its own tuple counts: every tuple is used before repeats, and later uses stay balanced. Ties are resolved uniformly from the world seed.

Each semantic orb shares one surface seed throughout a world. Only selected distinct tuples are rendered at 4096 square; each required output diameter is resized from that original and reused across matching bodies. Three selected frame/color tuples can require three textures at a given diameter. Existing exports remain unchanged; new generations record both exhaustion selection policies. The technical reference explains the cache keys and gameplay-integration boundary.

Completed exports contain portable `universe.json`, originals, derivatives, recipes, selected identities, seed/provenance metadata, one layout, maps, an overview, a catalogue and attribution. `universe.json` owns the exact collection and generation settings plus deterministic world data; its SHA-256 is recorded as `universe_sha256`. Raster checksums, timestamps and local renderer dependencies are kept outside this portable data. View them in the export gallery or under `exports/<run-id>/`. The **Completed world** dropdown shows the completion date/time in your local timezone alongside each hash, newest first. Older exports use the manifest file's modification time when no completion timestamp is recorded.

```powershell
python tools/universe_poc/generate.py --collection COLLECTION_ID --collection-revision REVISION --universe UNIVERSE_ID --universe-revision REVISION --seed 20261120 --output-count 3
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

`--demo` exercises real nine-frame authoring, saved layers/colors, collection pins and an export. The pipeline verifier checks cold captures, warm reuse, changed placement and changed seeds. Both renderer checks use 4096-square sources with bounded-resolution, single-world map exports; they are not full default-workload benchmarks. See [PERFORMANCE.md](PERFORMANCE.md) for recorded evidence.

Keep `orb_presets/`, `orb_collections/` and `universe_presets/` when preserving authored work. `defaults/` holds bundled definitions and attribution. `workspace/`, `cache/` and `diagnostics/` hold working files and verification artifacts; `exports/` holds completed outputs. Legacy conversion and historical extraction are explicit operations documented in the [technical reference](TECHNICAL_REFERENCE.md#historical-data-and-extraction).
