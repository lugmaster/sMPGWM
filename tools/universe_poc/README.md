# Universe Workshop

Local Python/Pillow and Godot prototype for curated body collections and four quadrant-anchored clusters. Game code is independent of this tool.

## Start

Install `python -m pip install -r tools/universe_poc/requirements.txt`, then double-click `start_web.cmd` or run:

```powershell
python tools/universe_poc/serve.py
```

Open the printed localhost URL. Only collection capture needs `source_project` (PixelPlanets) and `godot_executable` configured in `config.json`. Universe generation uses saved images and works without either dependency. The web application binds to localhost and rejects foreign origins.

## Author a preset

1. In **Preset builder**, choose Sun, Planet, or Moon and an allowed type. Palette slots and **Layers** checkboxes start from the upstream scene defaults. Toggle individual layers (such as clouds, rings, or flares); visibility is saved with each accepted recipe. Choose an asset seed and optional palette label; dithering defaults off.
2. **Generate nine frames** captures phases 0/9 through 8/9 of the same recipe at 4096 pixels. Inspect a thumbnail, select individual frames or all, select size categories, then **Add selected**. Capturing does not accept anything automatically. Changing recipe controls requires regeneration before acceptance; changing sizes reuses captures.
3. Repeat for each required role. The collection browser filters by role, size and type; readiness lists missing pools. Adding the same frame/size recipe twice does not duplicate its sampling weight.
4. Edit universe settings in the draft and apply them. Body diameter changes mark derivatives stale; **Rebuild derivatives from originals** explicitly prepares the new sizes without Godot.
5. **Save revision** publishes immutable membership and settings, and updates the preset pointer. **Save as independent preset** copies all required assets into a separate preset. Loading a revision opens an editable draft; prior revisions remain intact.

Use **Use recipe** on a collection entry to restore its saved controls, including
layer checkboxes. Generate new candidates after editing; existing accepted images
remain unchanged. Hidden layers retain their palette values. Switching type resets
layer options to that type's defaults; resetting the palette does not reset layers.

A complete default preset covers all twelve role/size combinations. A disabled role count does not require that pool. Partial collections can be saved and continued later, but cannot generate until their required pools are covered.

## Generate

In **Universe generator**, select a saved preset/revision and a universe seed. The saved revision owns layout settings. Generation selects accepted assets uniformly within each role/size pool, with replacement, and never renders new appearances.

The default 22 systems consist of one ultra-large and three large anchors randomly assigned to NW/NE/SW/SE, six balanced medium members, and twelve small systems filling local pockets. Anchor centers stay in their quadrants; cluster members may cross axes. Clearance uses actual envelopes, with 3,500 world units inside clusters and 8,000 between clusters. Local neighbor connectivity prevents isolated small satellites. These connections are validation/preview aids, not gameplay travel lanes.

```powershell
python tools/universe_poc/generate.py --preset PRESET_ID --revision REVISION_ID --seed 20261120
```

Revision and seed pin geometry and appearances; generator implementation and image/font dependency fingerprints are recorded. Verified complete exports may be reused. Incomplete output is never listed as a completed export. Increasing layout count preserves earlier layout identities and images.

## Files

- `presets/<id>/`: portable authored data, immutable revisions, retained originals, derivatives, thumbnails and attribution. Copy the directory to move a preset. See [preset format](presets/README.md).
- `workspace/drafts/`: disposable drafts and candidates; deleting these discards unsaved work.
- `workspace/renderer/`: prepared renderer copies keyed by source/adapter/engine fingerprints. Upstream files are never modified.
- `exports/<preset>/<revision>/<generator>/seed_<seed>/`: exact inputs, manifest, overview, collection catalogue, and per-layout JSON/maps/screens.
- `diagnostics/`: job errors and timings, renderer verification and browser screenshots.
- `cache/`: disposable candidate reuse data; no saved preset depends on it.

Generated workspace, exports, diagnostics and caches are ignored by Git. Curated presets remain eligible for backup/version control; PNGs follow the repository's existing asset policy. Generated assets are not automatically staged or committed. Legacy `runs/` is not read or served by the new application. Legacy cleanup remains a separate one-time operation.

## Verification

```powershell
cd tools/universe_poc
python -m unittest discover -v
```

Tests cover geometry across hundreds of seeds, portable immutable revisions, checksum failures, selection determinism, export reuse/failure handling, and localhost HTTP boundaries. See [performance measurements](PERFORMANCE.md).

Optional real-browser verification uses Playwright and installed Microsoft Edge:

```powershell
python -m pip install playwright
python serve.py --no-open --port 8766
# In a second terminal:
python verify_browser.py --demo
```

`--demo` deliberately authors a new portable preset through the UI (three selected frames per role, all sizes) and exports a universe. Without it, the browser check creates only an empty disposable draft. Screenshots and demonstration identifiers go under `diagnostics/browser/`. Actual shader verification is available in `verify_collection_renderer.py` and requires configured Godot/PixelPlanets.

`python verify_layer_ui.py` checks every type's layer checkboxes, keyboard use,
stale-candidate protection, and disabled-layer save/load in isolated storage.
`python verify_layers.py` checks layer visibility against real GPU pixels,
including transparent all-off frames and exact cache reuse for all ten types.

No live orbital simulation, factions, multiplayer replication, ships, trading, stations or combat are implemented here.
