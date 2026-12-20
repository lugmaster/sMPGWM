# Celestial Exporter

Author named celestial catalogues, preview their visual recipes, and export the YAML used by sMPGWM.

Install dependencies with `python -m pip install -r requirements.txt`, then run `start_web.cmd` or `python serve.py --open`. The local editor opens at `http://127.0.0.1:8765/`. Use `--port` to choose another port.

## Authoring

**Current Game** starts with the 5.0 catalogue and its 11 celestial recipes. Choose a saved definition or create a new one. Each definition is a complete catalogue with its own name, version and celestial entries. Use Save As to create a separate catalogue. Save replaces the selected catalogue. Definition names determine snake_case filenames under `definitions/`.

Edit celestials directly in the catalogue. Each entry has an explicit ID and display name, scene type, layer visibility, dither, palette, roles, sizes, station eligibility, occurrence weight and source resolution. Changing the display name keeps the ID intact. An empty sizes selection disables that entry's size eligibility. Enter a version beginning with `5.` followed by one or more digits. The editor preserves `5.10` and `5.1` as distinct revisions.

There are no revisions, member pins, or separate celestial libraries. Saved definitions contain only `name`, `version`, and `celestials`.

## Preview

Set `source_project` to the external PixelPlanets project and `godot_executable` to the installed Godot executable in `rendering.json`. Existing local settings are retained. The renderer uses the game's canonical star resources to match its four-color star surface.

Generate Preview renders one celestial with a fixed seed and neutral lighting. Cancel stops a queued or running preview. Preview jobs and renderer staging stay under `workspace/`; reusable images stay under `cache/`. Both folders are disposable and ignored by Git. Rendering uses an offscreen graphics window because Godot's headless renderer cannot capture these shaders.

## Export and deployment

Save pending edits, then select Export. A successful export atomically replaces `export/celestial_definitions.yml`.

The output contains the chosen `Version`, the fixed `SchemaVersion` of `"5.0"` and the `Celestials` list. The catalogue's editor name and preview data are excluded. Invalid exports leave the previous file intact. Git ignores the generated YAML.

The designer manually enters the desired version, reviews the export, and copies it into `sMPGWM.Game/assets/game_data/entities/worlds/celestial_definitions.yml`. The exporter never increments the version or modifies the game directory. After changing IDs, the designer must also update visual definition references in game data and run the game tests. Catalogue versions affect multiplayer compatibility but do not by themselves change world generation.

## Checks

Run `python -m unittest discover -s tools/celestial_exporter -p "test_*.py"` from the repository root. Storage, HTTP, export, and preview lifecycle checks use temporary directories and do not require a live Godot renderer. A real visual preview requires the configuration above.

Planet artwork and shaders: PixelPlanets by Deep-Fold, MIT, copyright 2020 Deep-Fold. The adapter license is included in `rendering/godot_adapter/LICENSE.PixelPlanets`.

YAML fields use PascalCase. Each celestial requires a lowercase `GameType`; definitions may share a type. Resource mappings and required planets reference this type rather than a visual definition ID. Each entry also requires the boolean `SupportsSpaceStation`: eligible planets receive a station, while suns and moons never do. This setting is independent of `GameType` and does not change celestial layout or visual variation.
